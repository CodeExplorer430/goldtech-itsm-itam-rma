"""Maintenance write barrier and scoped canary gate for populated incremental releases."""
from contextlib import contextmanager
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import re
import selectors
import subprocess

from infra.cloud import populated_backup as backup
from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.populated_preflight import target_digest, validate_manifest
from infra.cloud.populated_recovery import verify_open_edge
from infra.cloud.render_release import Smoke

CONTRACT_PREFIX = b'goldtech-populated-barrier-v1\0'
POPULATED_ADVISORY_LOCK_ID = 738192045618293041
DATABASE = 'goldtech_synthetic'
OWNER = 'goldtech_synthetic_owner'
RUNTIME = 'goldtech_runtime'
ALLOWED_OPERATIONS = frozenset({
    'read_ticket', 'record_work_log', 'verify_diagnosis', 'read_asset', 'read_rma',
})
EXPECTED_ADMIN_ROLES = (
    OWNER, 'postgres', 'cloud_admin', 'neon_superuser', 'neon_service', 'neon_monitoring',
)
CONTRACT_FIELDS = frozenset({
    'version', 'target_sha256', 'service_id', 'database', 'owner_role', 'runtime_role',
    'max_duration_seconds', 'canary_accounts', 'canary_ticket_ids', 'allowed_canary_operations',
    'deny_ordinary_login', 'deny_unrelated_writes', 'rbac_csrf_enforced', 'fail_closed_on_expiry',
})
_UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
_EMAIL_RE = re.compile(r'^[a-z0-9._-]+@goldtech\.example$')
_APP_NAME_RE = re.compile(r'^goldtech-populated-[0-9a-f]{32}$')


def _utc(value=None):
    return value or datetime.now(timezone.utc)


def _parse_instant(value):
    if not isinstance(value, str):
        raise ValueError('Barrier timestamp missing')
    try:
        instant = datetime.fromisoformat(value.replace('Z', '+00:00'))
    except ValueError:
        raise ValueError('Invalid barrier timestamp') from None
    if instant.tzinfo is None:
        raise ValueError('Barrier timestamp must include timezone')
    return instant


def validate_contract(contract):
    """Validate and return the deterministic SHA-256 digest of a barrier contract."""
    if not isinstance(contract, dict) or set(contract) != CONTRACT_FIELDS:
        raise ValueError('Require the exact maintenance barrier contract fields')
    if (type(contract['version']) is not int or contract['version'] != 1
            or not isinstance(contract['target_sha256'], str)
            or not re.fullmatch(r'[0-9a-f]{64}', contract['target_sha256'])
            or not isinstance(contract['service_id'], str)
            or not re.fullmatch(r'srv-[a-z0-9]+', contract['service_id'])
            or contract['database'] != DATABASE
            or contract['owner_role'] != OWNER
            or contract['runtime_role'] != RUNTIME
            or type(contract['max_duration_seconds']) is not int
            or not 60 <= contract['max_duration_seconds'] <= 14400
            or contract['deny_ordinary_login'] is not True
            or contract['deny_unrelated_writes'] is not True
            or contract['rbac_csrf_enforced'] is not True
            or contract['fail_closed_on_expiry'] is not True):
        raise ValueError('Invalid maintenance barrier contract')
    accounts = contract['canary_accounts']
    tickets = contract['canary_ticket_ids']
    ops = contract['allowed_canary_operations']
    if (not isinstance(accounts, list) or not accounts or accounts != sorted(set(accounts))
            or any(not isinstance(a, str) or not _EMAIL_RE.fullmatch(a) for a in accounts)
            or not isinstance(tickets, list) or not tickets or tickets != sorted(set(tickets))
            or any(not isinstance(t, str) or not _UUID_RE.fullmatch(t) for t in tickets)
            or not isinstance(ops, list) or not ops or ops != sorted(set(ops))
            or any(not isinstance(op, str) or op not in ALLOWED_OPERATIONS for op in ops)):
        raise ValueError('Invalid scoped canary policy in maintenance barrier contract')
    return hashlib.sha256(CONTRACT_PREFIX + canonical(contract)).hexdigest()


def contract_digest(contract):
    return validate_contract(contract)


def read_contract(path):
    with backup.open_private_input(Path(path)) as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError('Barrier contract is too large')
    contract = json.loads(raw, object_pairs_hook=unique_fields)
    return contract, validate_contract(contract)


def barrier_env_vars(contract, mode, expires_at):
    """Build exact Render environment variables for server-side MaintenanceBarrierMiddleware."""
    validate_contract(contract)
    _parse_instant(expires_at)
    if mode == 'closed':
        return {
            'MaintenanceBarrier__Mode': 'closed',
            'MaintenanceBarrier__ExpiresAt': expires_at,
        }
    if mode == 'canary':
        return {
            'MaintenanceBarrier__Mode': 'canary',
            'MaintenanceBarrier__ExpiresAt': expires_at,
            'MaintenanceBarrier__CanaryAccounts': ','.join(contract['canary_accounts']),
            'MaintenanceBarrier__CanaryTicketIds': ','.join(contract['canary_ticket_ids']),
            'MaintenanceBarrier__AllowedOperations': ','.join(contract['allowed_canary_operations']),
        }
    raise ValueError('Unsupported server-side maintenance barrier mode')


def strip_barrier_env_vars(environment):
    return {
        k: v for k, v in environment.items()
        if not k.replace('__', ':').casefold().startswith('maintenancebarrier:')
    }


def _apply_render_env(render, service_id, settings):
    if hasattr(render, 'api'):
        render.api(
            f'/services/{service_id}/env-vars',
            [{'key': k, 'value': v} for k, v in settings.items()],
            method='PUT',
        )
        if render.environment(service_id) != settings:
            raise ValueError('Render environment update did not match expected barrier state')
    elif hasattr(render, 'set_environment'):
        render.set_environment(service_id, settings)


def _bind_contract(contract, manifest):
    validate_manifest(manifest)
    digest = validate_contract(contract)
    if (digest != manifest['barrier_contract_sha256']
            or contract['target_sha256'] != target_digest(manifest)
            or contract['service_id'] != manifest['service']):
        raise ValueError('Maintenance barrier contract does not match the approved release')
    return digest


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


def _enforce_db_lock(exec_sql, *, session_app_name=None):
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
def db_advisory_lock(owner_env, *, session_app_name):
    """Hold a distinct PostgreSQL session advisory lock across an incremental operator run."""
    if not isinstance(session_app_name, str) or not _APP_NAME_RE.fullmatch(session_app_name):
        raise ValueError('Invalid operator session application_name nonce')
    binaries = backup._postgres_tools()
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | owner_env | {
        'PGCONNECT_TIMEOUT': owner_env.get('PGCONNECT_TIMEOUT', '20'),
        'PGAPPNAME': session_app_name,
    }
    with subprocess.Popen(
        [binaries['psql'], '-XqwAt', '-v', 'ON_ERROR_STOP=1'],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        text=True, env=env,
    ) as session:
        try:
            session.stdin.write(f'SELECT pg_try_advisory_lock({POPULATED_ADVISORY_LOCK_ID});\n')
            session.stdin.flush()
            with selectors.DefaultSelector() as selector:
                selector.register(session.stdout, selectors.EVENT_READ)
                if not selector.select(timeout=30) or session.stdout.readline().strip() != 't':
                    raise ValueError('Another populated operator run holds the database advisory lock')
            yield
        finally:
            session.terminate()
            try:
                session.wait(timeout=10)
            except subprocess.TimeoutExpired:
                session.kill()


def engage_barrier(ledger, render, exec_sql, contract, manifest, *, now=None, session_app_name=None):
    """Lock DB runtime FIRST, then suspend Render, and record signed barrier state."""
    digest = _bind_contract(contract, manifest)
    instant = _utc(now)
    service_id = manifest['service']
    db_state = _enforce_db_lock(exec_sql, session_app_name=session_app_name)
    render.set_suspended(service_id, True)
    service, _ = render.service(service_id)
    if service.get('suspended') != 'suspended':
        raise ValueError('Render service is not suspended for maintenance barrier')
    expires = instant + timedelta(seconds=contract['max_duration_seconds'])
    record = {
        'state': 'engaged',
        'contract_sha256': digest,
        'target_sha256': contract['target_sha256'],
        'service_id': service_id,
        'engaged_at': instant.isoformat(),
        'expires_at': expires.isoformat(),
        'render_suspended': True,
        'runtime_blocked': True,
        'active_non_operator_sessions': db_state['non_operator_sessions'],
        'canary_mode': False,
    }
    ledger.write('barrier', record)
    return record


def verify_barrier(ledger, render, exec_sql, contract, manifest, *,
                   allow_canary=False, now=None, session_app_name=None):
    """Fail closed if the maintenance barrier is missing, expired, tampered, or lost live."""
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
            raise ValueError('Maintenance barrier is not in engaged state')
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
        raise ValueError('Maintenance barrier is not in scoped canary verification state')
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
                        deploy_id, canary_duration_seconds=300, now=None, session_app_name=None):
    """Transition engaged barrier to a bounded scoped acceptance canary window."""
    if not isinstance(deploy_id, str) or not re.fullmatch(r'dep-[a-z0-9]+', deploy_id):
        raise ValueError('Invalid deployment ID for scoped canary window')
    if type(canary_duration_seconds) is not int or not 30 <= canary_duration_seconds <= 900:
        raise ValueError('Scoped canary window duration must be between 30 and 900 seconds')
    instant = _utc(now)
    current = verify_barrier(ledger, render, exec_sql, contract, manifest,
                             allow_canary=False, now=instant, session_app_name=session_app_name)
    expires = _parse_instant(current['expires_at'])
    canary_expires = min(expires, instant + timedelta(seconds=canary_duration_seconds))
    if instant >= canary_expires:
        raise ValueError('Insufficient barrier window remaining for scoped canary')
    service_id = manifest['service']
    try:
        if hasattr(render, 'environment'):
            base_env = strip_barrier_env_vars(render.environment(service_id))
            canary_env = base_env | barrier_env_vars(contract, 'canary', canary_expires.isoformat())
            _apply_render_env(render, service_id, canary_env)
        _enable_runtime_db(exec_sql, session_app_name=session_app_name)
        render.set_suspended(service_id, False)
        service, _ = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render failed to enter scoped acceptance canary window')
    except Exception:
        _enforce_db_lock(exec_sql, session_app_name=session_app_name)
        try:
            render.set_suspended(service_id, True)
        except Exception:
            pass
        raise
    updated = current | {
        'state': 'canary',
        'deploy_id': deploy_id,
        'canary_mode': True,
        'canary_started_at': instant.isoformat(),
        'canary_expires_at': canary_expires.isoformat(),
        'render_suspended': False,
        'runtime_blocked': False,
    }
    ledger.write('barrier', updated)
    return updated


def validate_canary_request(contract, *, account, ticket_id, operation,
                            authenticated_session=True, csrf_verified=True):
    """Enforce scoped synthetic acceptance rules while barrier is in canary mode."""
    validate_contract(contract)
    if authenticated_session is not True or csrf_verified is not True:
        raise ValueError('Canary operations require pre-issued authenticated session and CSRF/RBAC enforcement')
    if account not in contract['canary_accounts']:
        raise ValueError('Account is outside the designated synthetic canary scope')
    if ticket_id not in contract['canary_ticket_ids']:
        raise ValueError('Ticket is outside the designated synthetic canary scope')
    if operation not in contract['allowed_canary_operations']:
        raise ValueError('Operation is not approved for scoped canary acceptance')


def reengage_barrier(ledger, render, exec_sql, contract, manifest, *,
                     reason='acceptance_failed', now=None, session_app_name=None):
    """Fail closed by locking DB first, re-suspending Render, and preserving initial TTL."""
    digest = _bind_contract(contract, manifest)
    instant = _utc(now)
    service_id = manifest['service']
    db_state = _enforce_db_lock(exec_sql, session_app_name=session_app_name)
    render.set_suspended(service_id, True)
    service, _ = render.service(service_id)
    if service.get('suspended') != 'suspended':
        raise ValueError('Render service failed to re-suspend for maintenance barrier')
    try:
        prior = ledger.read('barrier')
        if (prior.get('contract_sha256') == digest
                and prior.get('target_sha256') == contract['target_sha256']
                and prior.get('service_id') == service_id
                and 'expires_at' in prior):
            engaged_at = prior['engaged_at']
            expires_at = prior['expires_at']
        else:
            engaged_at = instant.isoformat()
            expires_at = (instant + timedelta(seconds=contract['max_duration_seconds'])).isoformat()
    except FileNotFoundError:
        engaged_at = instant.isoformat()
        expires_at = (instant + timedelta(seconds=contract['max_duration_seconds'])).isoformat()
    record = {
        'state': 'engaged',
        'contract_sha256': digest,
        'target_sha256': contract['target_sha256'],
        'service_id': service_id,
        'engaged_at': engaged_at,
        'expires_at': expires_at,
        'render_suspended': True,
        'runtime_blocked': True,
        'active_non_operator_sessions': db_state['non_operator_sessions'],
        'canary_mode': False,
        'reengaged_reason': str(reason),
    }
    ledger.write('barrier', record)
    return record


def release_barrier(ledger, render, exec_sql, contract, manifest, acceptance_record, *,
                    now=None, session_app_name=None, smoke_factory=Smoke):
    """Reload Render without barrier env, verify open edge (400 not 503), then mark released."""
    digest = _bind_contract(contract, manifest)
    instant = _utc(now)
    current = verify_barrier(ledger, render, exec_sql, contract, manifest,
                             allow_canary=True, now=instant, session_app_name=session_app_name)
    if not isinstance(acceptance_record, dict):
        raise ValueError('Authenticated acceptance or recovery record is required to release barrier')
    if current.get('deploy_id') != acceptance_record.get('deploy_id'):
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
    release_image = manifest['candidate_image'] if is_acceptance else acceptance_record['recovery_image']
    service_id = manifest['service']
    try:
        clean_env = strip_barrier_env_vars(render.environment(service_id)) if hasattr(render, 'environment') else None
        _enable_runtime_db(exec_sql, session_app_name=session_app_name)
        if hasattr(render, 'deploy') and clean_env is not None:
            reloaded_deploy_id = render.deploy(service_id, release_image, clean_env, ledger, 'release')
        else:
            if clean_env is not None:
                _apply_render_env(render, service_id, clean_env)
            render.set_suspended(service_id, False)
            reloaded_deploy_id = acceptance_record['deploy_id']
        service, origin = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render service failed to resume on barrier release')
        if smoke_factory is not None:
            verify_open_edge(origin, smoke_factory=smoke_factory)
    except Exception:
        _enforce_db_lock(exec_sql, session_app_name=session_app_name)
        try:
            render.set_suspended(service_id, True)
        except Exception:
            pass
        raise
    released = current | {
        'state': 'released', 'released_at': instant.isoformat(),
        'release_reason': 'live_acceptance_passed' if is_acceptance else 'verified_recovery_passed',
        'deploy_id': reloaded_deploy_id, 'pre_release_deploy_id': acceptance_record['deploy_id'],
        'post_release_edge_verified': smoke_factory is not None,
        'render_suspended': False, 'runtime_blocked': False, 'canary_mode': False,
    }
    ledger.write('barrier', released)
    return released
