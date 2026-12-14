"""Maintenance write barrier and scoped canary gate for populated incremental releases."""
from contextlib import contextmanager
from datetime import datetime, timedelta, timezone
import hashlib
import json
import re

from infra.cloud import populated_backup as backup
from infra.cloud.populated_barrier_contract import (
    ALLOWED_OPERATIONS,
    CONTRACT_FIELDS,
    CONTRACT_PREFIX,
    DATABASE,
    OWNER,
    RUNTIME,
    _bind_contract,
    _parse_instant,
    barrier_env_vars,
    contract_digest,
    read_contract,
    strip_barrier_env_vars,
    validate_canary_request,
    validate_contract,
)
from infra.cloud.populated_lock import AdvisoryLockGuard, KEEPALIVE_CONNINFO, open_advisory_lock
from infra.cloud.populated_recovery import (
    terminate_migration_backend,
    verify_canary_edge,
    verify_closed_edge,
    verify_open_edge,
)
from infra.cloud.render_release import Smoke, validate_deploy

POPULATED_ADVISORY_LOCK_ID = 738192045618293041
EXPECTED_ADMIN_ROLES = (
    OWNER, 'postgres', 'cloud_admin', 'neon_superuser', 'neon_service', 'neon_monitoring',
)
_APP_NAME_RE = re.compile(r'^goldtech-populated-[0-9a-f]{32}$')


class ContainmentError(ValueError):
    """Critical operator error raised when fail-closed barrier containment fails."""

    def __init__(self, message, *, root_error=None, containment_outcome=None):
        super().__init__(message)
        self.root_error = root_error
        self.containment_outcome = containment_outcome


def _utc(value=None):
    return value or datetime.now(timezone.utc)


def _sanitize_error(error):
    if error is None:
        return None
    if isinstance(error, ContainmentError) and error.root_error is not None:
        error = error.root_error
    if isinstance(error, ValueError):
        return f'{type(error).__name__}: {error}'
    return type(error).__name__


def _inspect_db_barrier(exec_sql, *, session_app_name=None, allow_runtime_connect=False):
    if session_app_name is not None:
        if not isinstance(session_app_name, str) or not _APP_NAME_RE.fullmatch(session_app_name):
            raise ValueError('Invalid operator session application_name nonce')
        session_filter = f"AND NOT (usename = '{OWNER}' AND application_name = '{session_app_name}')"
    else:
        session_filter = ''
    allowed_roles = list(EXPECTED_ADMIN_ROLES) + ([RUNTIME] if allow_runtime_connect else [])
    allowed_sql = ', '.join(f"'{role}'" for role in allowed_roles)
    raw = exec_sql(f"""
        SELECT json_build_object(
            'runtime_can_login', (SELECT rolcanlogin FROM pg_roles WHERE rolname = '{RUNTIME}'),
            'runtime_has_connect', has_database_privilege('{RUNTIME}', '{DATABASE}', 'CONNECT'),
            'public_has_connect', has_database_privilege('public', '{DATABASE}', 'CONNECT'),
            'non_operator_sessions', (
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = '{DATABASE}'
                  AND pid <> pg_backend_pid()
                  AND backend_type = 'client backend'
                  {session_filter}
            ),
            'prepared_xacts', (
                SELECT count(*) FROM pg_prepared_xacts WHERE database = '{DATABASE}'
            ),
            'unexpected_login_connectors', (
                SELECT count(*) FROM pg_roles
                WHERE rolcanlogin
                  AND has_database_privilege(oid, '{DATABASE}', 'CONNECT')
                  AND rolname NOT IN ({allowed_sql})
            )
        )::text;
    """)
    state = json.loads(raw)
    required_keys = {
        'runtime_can_login', 'runtime_has_connect', 'public_has_connect',
        'non_operator_sessions', 'prepared_xacts', 'unexpected_login_connectors',
    }
    if not isinstance(state, dict) or set(state) != required_keys:
        raise ValueError('Unexpected database barrier state payload')
    return state


def _enforce_db_lock(exec_sql, *, session_app_name=None, migration_app_name=None):
    if migration_app_name is not None:
        terminate_migration_backend(exec_sql, migration_app_name)
    exec_sql(f"""
        REVOKE CONNECT, TEMPORARY ON DATABASE {DATABASE} FROM PUBLIC;
        REVOKE CONNECT, TEMPORARY ON DATABASE {DATABASE} FROM {RUNTIME};
        ALTER ROLE {RUNTIME} NOLOGIN;
        SELECT pg_terminate_backend(pid, 5000)
        FROM pg_stat_activity
        WHERE datname = '{DATABASE}'
          AND pid <> pg_backend_pid()
          AND usename = '{RUNTIME}';
    """)
    state = _inspect_db_barrier(exec_sql, session_app_name=session_app_name, allow_runtime_connect=False)
    if (state['runtime_can_login'] is not False or state['runtime_has_connect'] is not False
            or state['public_has_connect'] is not False or state['non_operator_sessions'] != 0
            or state['prepared_xacts'] != 0 or state['unexpected_login_connectors'] != 0):
        raise ValueError('Database write barrier failed: active writers, prepared xacts, or login connectors remain')
    return state


def _enable_runtime_db(exec_sql, *, session_app_name=None):
    exec_sql(f"""
        REVOKE CONNECT, TEMPORARY ON DATABASE {DATABASE} FROM PUBLIC;
        GRANT CONNECT ON DATABASE {DATABASE} TO {RUNTIME};
        ALTER ROLE {RUNTIME} LOGIN;
    """)
    state = _inspect_db_barrier(exec_sql, session_app_name=session_app_name, allow_runtime_connect=True)
    if (state['runtime_can_login'] is not True or state['runtime_has_connect'] is not True
            or state['public_has_connect'] is not False or state['prepared_xacts'] != 0
            or state['unexpected_login_connectors'] != 0):
        raise ValueError('Failed to restore least-privilege runtime database connectivity')
    return state


@contextmanager
def db_advisory_lock(owner_env, *, session_app_name, exec_sql=None, heartbeat_interval=30):
    """Hold a distinct PostgreSQL session advisory lock with keepalives and liveness checks."""
    if not isinstance(session_app_name, str) or not _APP_NAME_RE.fullmatch(session_app_name):
        raise ValueError('Invalid operator session application_name nonce')
    binaries = backup._postgres_tools()
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | owner_env | {
        'PGCONNECT_TIMEOUT': owner_env.get('PGCONNECT_TIMEOUT', '20'), 'PGAPPNAME': session_app_name,
    }
    with open_advisory_lock(
        binaries['psql'], env, POPULATED_ADVISORY_LOCK_ID,
        session_app_name=session_app_name, exec_sql=exec_sql, heartbeat_interval=heartbeat_interval,
        unavailable_message='Another populated operator run holds the database advisory lock',
    ) as guard:
        yield guard


def _prior_barrier_window(ledger, digest, contract, service_id, instant, *,
                          fresh_recovery_window=False, recovery_duration_seconds=None):
    duration = recovery_duration_seconds if recovery_duration_seconds is not None else contract['max_duration_seconds']
    if type(duration) is not int or not 60 <= duration <= contract['max_duration_seconds']:
        raise ValueError('Recovery barrier duration must be between 60 seconds and contract max_duration_seconds')
    fresh = (instant.isoformat(), (instant + timedelta(seconds=duration)).isoformat())
    try:
        prior = ledger.read('barrier')
        if (prior.get('contract_sha256') == digest
                and prior.get('target_sha256') == contract['target_sha256']
                and prior.get('service_id') == service_id
                and 'engaged_at' in prior and 'expires_at' in prior):
            prior_state = prior.get('state')
            if prior_state == 'released':
                return fresh
            canary_exp = _parse_instant(prior['canary_expires_at']) if prior.get('canary_expires_at') else None
            expired = instant >= _parse_instant(prior['expires_at']) or (canary_exp is not None and instant >= canary_exp)
            if fresh_recovery_window and prior_state in ('faulted', 'engaged', 'canary') and expired:
                return fresh
            return prior['engaged_at'], prior['expires_at']
    except (FileNotFoundError, ValueError):
        pass
    return fresh


def _write_containment_record(ledger, digest, contract, service_id, engaged_at, expires_at, instant, *,
                              state, outcome, reason, root_error, db_state, db_err, suspend_err):
    db_lock_ok = db_err is None
    render_suspend_ok = suspend_err is None
    record = {
        'state': state,
        'contract_sha256': digest,
        'target_sha256': contract['target_sha256'],
        'service_id': service_id,
        'engaged_at': engaged_at,
        'expires_at': expires_at,
        'render_suspended': render_suspend_ok,
        'runtime_blocked': db_lock_ok,
        'db_lock_ok': db_lock_ok,
        'render_suspend_ok': render_suspend_ok,
        'active_non_operator_sessions': db_state['non_operator_sessions'] if db_state else None,
        'canary_mode': False,
        'reengaged_reason': str(reason),
        'root_error': _sanitize_error(root_error),
        'containment_outcome': outcome,
        'db_lock_error': _sanitize_error(db_err),
        'render_suspend_error': _sanitize_error(suspend_err),
        'faulted_at': instant.isoformat(),
    }
    ledger.write('barrier', record)
    return record


def contain_fault(ledger, render, exec_sql, contract, manifest, *, reason, root_error=None,
                  now=None, session_app_name=None, migration_app_name=None,
                  contained_state='faulted', fresh_recovery_window=False,
                  recovery_duration_seconds=None):
    """Attempt fail-closed DB lock + Render suspend, persist explicit ledger state, never swallow failures."""
    digest, instant, service_id = _bind_contract(contract, manifest), _utc(now), manifest['service']
    db_state, db_err, suspend_err = None, None, None
    try:
        db_state = _enforce_db_lock(
            exec_sql, session_app_name=session_app_name, migration_app_name=migration_app_name,
        )
    except Exception as exc:
        db_err = exc
    try:
        render.set_suspended(service_id, True)
        service, _ = render.service(service_id)
        if service.get('suspended') != 'suspended':
            raise ValueError('Render service failed to reach suspended state during containment')
    except Exception as exc:
        suspend_err = exc
    if db_err is None and suspend_err is None:
        state, outcome = contained_state, 'contained'
    elif db_err is not None and suspend_err is not None:
        state, outcome = 'containment_failed', 'db_lock_and_render_suspend_failed'
    elif suspend_err is not None:
        state, outcome = 'containment_failed', 'render_suspend_failed'
    else:
        state, outcome = 'containment_failed', 'db_lock_failed'
    engaged_at, expires_at = _prior_barrier_window(
        ledger, digest, contract, service_id, instant,
        fresh_recovery_window=fresh_recovery_window,
        recovery_duration_seconds=recovery_duration_seconds,
    )
    record = _write_containment_record(
        ledger, digest, contract, service_id, engaged_at, expires_at, instant,
        state=state, outcome=outcome, reason=reason, root_error=root_error,
        db_state=db_state, db_err=db_err, suspend_err=suspend_err,
    )
    if state == 'containment_failed':
        raise ContainmentError(
            f'CRITICAL: Maintenance barrier containment failed ({outcome}) during {reason}',
            root_error=root_error, containment_outcome=outcome,
        ) from (suspend_err or db_err)
    return record


def _assert_live_deploy_digest(render, service_id, deploy_id, image):
    if not hasattr(render, 'current'):
        return
    live = [item for item in render.current(service_id) if item.get('status') == 'live']
    if len(live) != 1:
        raise ValueError('Expected exactly one live Render deployment for barrier transition')
    validate_deploy(live[0], deploy_id, image)


def engage_barrier(ledger, render, exec_sql, contract, manifest, *, now=None,
                   session_app_name=None, lock_guard=None):
    """Lock DB runtime FIRST, then suspend Render, and record signed barrier state."""
    digest = _bind_contract(contract, manifest)
    if lock_guard is not None:
        lock_guard.assert_held()
    instant = _utc(now)
    service_id = manifest['service']
    db_state = _enforce_db_lock(exec_sql, session_app_name=session_app_name)
    expires = instant + timedelta(seconds=contract['max_duration_seconds'])
    try:
        render.set_suspended(service_id, True)
        service, _ = render.service(service_id)
        if service.get('suspended') != 'suspended':
            raise ValueError('Render service is not suspended for maintenance barrier')
    except Exception as exc:
        _write_containment_record(
            ledger, digest, contract, service_id, instant.isoformat(), expires.isoformat(), instant,
            state='containment_failed', outcome='render_suspend_failed',
            reason='engage_barrier_suspend_failed', root_error=exc,
            db_state=db_state, db_err=None, suspend_err=exc,
        )
        raise ContainmentError(
            'CRITICAL: DB locked but Render service suspension failed while engaging barrier',
            root_error=exc, containment_outcome='render_suspend_failed',
        ) from exc
    record = {
        'state': 'engaged', 'contract_sha256': digest,
        'target_sha256': contract['target_sha256'], 'service_id': service_id,
        'engaged_at': instant.isoformat(), 'expires_at': expires.isoformat(),
        'render_suspended': True, 'runtime_blocked': True,
        'active_non_operator_sessions': db_state['non_operator_sessions'], 'canary_mode': False,
    }
    ledger.write('barrier', record)
    return record


def verify_barrier(ledger, render, exec_sql, contract, manifest, *,
                   allow_canary=False, now=None, session_app_name=None):
    """Fail closed if the maintenance barrier is missing, expired, tampered, faulted, or lost live."""
    digest = _bind_contract(contract, manifest)
    instant = _utc(now)
    try:
        record = ledger.read('barrier')
    except FileNotFoundError:
        raise ValueError('Maintenance barrier checkpoint is missing') from None
    if (record.get('contract_sha256') != digest
            or record.get('target_sha256') != contract['target_sha256']
            or record.get('service_id') != manifest['service']):
        raise ValueError('Maintenance barrier checkpoint does not match this release')
    expires = _parse_instant(record.get('expires_at'))
    if instant >= expires:
        raise ValueError('Maintenance barrier expired; release must halt fail-closed')
    state = record.get('state')
    service, _ = render.service(manifest['service'])
    db_state = _inspect_db_barrier(exec_sql, session_app_name=session_app_name, allow_runtime_connect=allow_canary)
    if not allow_canary:
        if state != 'engaged':
            raise ValueError(f'Maintenance barrier is not in engaged state (state={state})')
        if (service.get('suspended') != 'suspended'
                or db_state['runtime_can_login'] is not False
                or db_state['runtime_has_connect'] is not False
                or db_state['public_has_connect'] is not False
                or db_state['non_operator_sessions'] != 0
                or db_state['prepared_xacts'] != 0
                or db_state['unexpected_login_connectors'] != 0):
            raise ValueError('Live maintenance barrier state lost or unverifiable')
        return record
    if state != 'canary':
        raise ValueError(f'Maintenance barrier is not in scoped canary verification state (state={state})')
    canary_expires = _parse_instant(record.get('canary_expires_at'))
    if instant >= canary_expires or canary_expires > expires:
        raise ValueError('Scoped acceptance canary window expired; re-engage barrier')
    if (not isinstance(record.get('deploy_id'), str)
            or not re.fullmatch(r'dep-[a-z0-9]+', record['deploy_id'])
            or service.get('suspended') != 'not_suspended'
            or db_state['runtime_can_login'] is not True
            or db_state['runtime_has_connect'] is not True
            or db_state['public_has_connect'] is not False
            or db_state['prepared_xacts'] != 0
            or db_state['unexpected_login_connectors'] != 0):
        raise ValueError('Scoped acceptance canary live state is invalid')
    return record


def enter_canary_window(ledger, render, exec_sql, contract, manifest, *,
                        deploy_id=None, image=None, canary_duration_seconds=300,
                        canary_expires_at=None, phase=None, now=None,
                        session_app_name=None, smoke_factory=Smoke, lock_guard=None):
    """Transition engaged barrier to canary via two-stage closed->canary real Render deploys."""
    if deploy_id is not None and (not isinstance(deploy_id, str) or not re.fullmatch(r'dep-[a-z0-9]+', deploy_id)):
        raise ValueError('Invalid deployment ID for scoped canary window')
    if type(canary_duration_seconds) is not int or not 30 <= canary_duration_seconds <= 900:
        raise ValueError('Scoped canary window duration must be between 30 and 900 seconds')
    if not hasattr(render, 'deploy') or not hasattr(render, 'environment'):
        raise ValueError('Render deploy client is required for safe maintenance barrier transitions')
    if smoke_factory is None:
        raise ValueError('Edge smoke verifier is required for safe maintenance barrier transitions')
    if lock_guard is not None:
        lock_guard.assert_held()
    instant = _utc(now)
    current = verify_barrier(ledger, render, exec_sql, contract, manifest,
                             allow_canary=False, now=instant, session_app_name=session_app_name)
    expires = _parse_instant(current['expires_at'])
    canary_expires = _parse_instant(canary_expires_at) if canary_expires_at is not None else min(
        expires, instant + timedelta(seconds=canary_duration_seconds),
    )
    if canary_expires > expires or instant >= canary_expires:
        raise ValueError('Invalid or insufficient barrier window remaining for scoped canary')
    target_image = image or manifest['candidate_image']
    service_id = manifest['service']
    canary_expires_iso = canary_expires.isoformat()
    canary_phase = phase or (
        'canary-' + hashlib.sha256(f'{target_image}:{canary_expires_iso}'.encode('utf-8')).hexdigest()[:12]
    )
    try:
        base_env = strip_barrier_env_vars(render.environment(service_id))
        closed_env = base_env | barrier_env_vars(contract, 'closed', current['expires_at'])
        canary_env = base_env | barrier_env_vars(contract, 'canary', canary_expires_iso)
        db_locked = _inspect_db_barrier(exec_sql, session_app_name=session_app_name, allow_runtime_connect=False)
        if db_locked['runtime_can_login'] is not False or db_locked['runtime_has_connect'] is not False:
            raise ValueError('Runtime database role must remain locked during closed-mode bootstrap deploy')
        closed_deploy_id = render.deploy(service_id, target_image, closed_env, ledger, canary_phase + '-closed')
        _assert_live_deploy_digest(render, service_id, closed_deploy_id, target_image)
        service, origin = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render failed to reach live closed-mode bootstrap deploy')
        verify_closed_edge(origin, smoke_factory=smoke_factory)
        if lock_guard is not None:
            lock_guard.assert_held()
        if hasattr(render, 'check_deploy_preconditions'):
            render.check_deploy_preconditions(service_id, target_image, canary_env, ledger, canary_phase)
        _enable_runtime_db(exec_sql, session_app_name=session_app_name)
        canary_deploy_id = render.deploy(service_id, target_image, canary_env, ledger, canary_phase)
        _assert_live_deploy_digest(render, service_id, canary_deploy_id, target_image)
        service, origin = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render failed to enter scoped acceptance canary window')
        verify_canary_edge(origin, smoke_factory=smoke_factory)
    except Exception as exc:
        contain_fault(
            ledger, render, exec_sql, contract, manifest,
            reason='enter_canary_failed', root_error=exc, now=instant,
            session_app_name=session_app_name, contained_state='faulted',
        )
        raise
    updated = current | {
        'state': 'canary', 'deploy_id': canary_deploy_id, 'closed_deploy_id': closed_deploy_id,
        'canary_mode': True, 'canary_started_at': instant.isoformat(),
        'canary_expires_at': canary_expires_iso, 'render_suspended': False, 'runtime_blocked': False,
    }
    ledger.write('barrier', updated)
    return updated


def reengage_barrier(ledger, render, exec_sql, contract, manifest, *,
                     reason='acceptance_failed', now=None, session_app_name=None,
                     root_error=None, migration_app_name=None,
                     fresh_recovery_window=False, recovery_duration_seconds=None):
    """Fail closed by locking DB first, re-suspending Render, and preserving active TTL (fresh on released)."""
    return contain_fault(
        ledger, render, exec_sql, contract, manifest,
        reason=reason, root_error=root_error, now=now,
        session_app_name=session_app_name, migration_app_name=migration_app_name,
        contained_state='engaged', fresh_recovery_window=fresh_recovery_window,
        recovery_duration_seconds=recovery_duration_seconds,
    )


def release_barrier(ledger, render, exec_sql, contract, manifest, acceptance_record, *,
                    now=None, session_app_name=None, smoke_factory=Smoke, lock_guard=None,
                    release_phase=None):
    """Reload Render without barrier env via real deploy, verify open edge, then mark released."""
    digest = _bind_contract(contract, manifest)
    if lock_guard is not None:
        lock_guard.assert_held()
    if smoke_factory is None:
        raise ValueError('Edge smoke verifier is required to release maintenance barrier')
    instant = _utc(now)
    current = verify_barrier(ledger, render, exec_sql, contract, manifest,
                             allow_canary=True, now=instant, session_app_name=session_app_name)
    if not isinstance(acceptance_record, dict) or current.get('deploy_id') != acceptance_record.get('deploy_id'):
        raise ValueError('Acceptance/recovery deploy_id does not match active canary barrier')
    is_acceptance = (
        acceptance_record.get('acceptance_passed') is True
        and acceptance_record.get('target_sha256') == contract['target_sha256']
        and acceptance_record.get('barrier_contract_sha256') == digest
        and acceptance_record.get('candidate_image') == manifest['candidate_image']
    )
    is_recovery = (
        acceptance_record.get('recovery_verified') is True
        and acceptance_record.get('prior_backup_is_zero_loss') is False
        and acceptance_record.get('target_sha256') == contract['target_sha256']
        and acceptance_record.get('barrier_contract_sha256') == digest
        and isinstance(acceptance_record.get('recovery_image'), str)
    )
    if not (is_acceptance or is_recovery):
        raise ValueError('Refusing to release maintenance barrier without verified acceptance or recovery')
    if not hasattr(render, 'deploy') or not hasattr(render, 'environment'):
        raise ValueError('Render deploy client is required to release maintenance barrier')
    phase = release_phase or ('release' if is_acceptance else 'recovery-release')
    if not isinstance(phase, str) or not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,63}', phase):
        raise ValueError('Invalid barrier release deploy phase')
    release_image = manifest['candidate_image'] if is_acceptance else acceptance_record['recovery_image']
    service_id = manifest['service']
    try:
        clean_env = strip_barrier_env_vars(render.environment(service_id))
        if lock_guard is not None:
            lock_guard.assert_held()
        _enable_runtime_db(exec_sql, session_app_name=session_app_name)
        reloaded_deploy_id = render.deploy(service_id, release_image, clean_env, ledger, phase)
        _assert_live_deploy_digest(render, service_id, reloaded_deploy_id, release_image)
        service, origin = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render service failed to resume on barrier release')
        verify_open_edge(origin, smoke_factory=smoke_factory)
    except Exception as exc:
        contain_fault(
            ledger, render, exec_sql, contract, manifest,
            reason='release_barrier_failed', root_error=exc, now=instant,
            session_app_name=session_app_name, contained_state='faulted',
        )
        raise
    released = current | {
        'state': 'released', 'released_at': instant.isoformat(),
        'release_reason': 'live_acceptance_passed' if is_acceptance else 'verified_recovery_passed',
        'deploy_id': reloaded_deploy_id, 'pre_release_deploy_id': acceptance_record['deploy_id'],
        'post_release_edge_verified': True,
        'render_suspended': False, 'runtime_blocked': False, 'canary_mode': False,
    }
    ledger.write('barrier', released)
    return released
