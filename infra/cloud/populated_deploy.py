"""Two-stage barrier-safe Render deployment and fresh transition revalidation."""
import argparse
from datetime import datetime, timedelta, timezone
import os
from pathlib import Path
import secrets
from urllib.parse import urlsplit

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud.populated_recovery import verify_canary_edge, verify_closed_edge
from infra.cloud.release import verify_main
from infra.cloud.render_release import Smoke, validate_deploy


def _utc_now(now=None):
    return now or datetime.now(timezone.utc)


def validate_render_base_env(render, manifest, expected_host, *, allow_barrier_vars=True):
    """Revalidate Render service invariants and base runtime environment before dangerous transitions."""
    service_id = manifest['service']
    service, origin = render.service(service_id)
    raw_env = render.environment(service_id)
    if not isinstance(raw_env, dict):
        raise ValueError('Invalid Render environment')
    normalized = {}
    for key, value in raw_env.items():
        if not isinstance(key, str) or not isinstance(value, str):
            raise ValueError('Invalid Render environment')
        name = key.replace('__', ':').casefold()
        if name in normalized:
            raise ValueError('Ambiguous Render environment')
        normalized[name] = value
    parsed_origin = urlsplit(origin)
    if (parsed_origin.scheme != 'https' or not parsed_origin.hostname
            or normalized.get('renderingress:host') != parsed_origin.hostname
            or normalized.get('aspnetcore_environment') != 'Staging'
            or normalized.get('ai:enabled', '').casefold() != 'false'
            or normalized.get('ai:allowexternalsynthetic', '').casefold() != 'false'
            or normalized.get('ai:syntheticdataonly', '').casefold() != 'false'
            or any(k.startswith('stagingproxy:')
                   or k in ('dotnet_startup_hooks', 'complus_startup_hooks', 'ld_preload')
                   for k in normalized)):
        raise ValueError('Render base environment drifted from approved staging invariants')
    if not allow_barrier_vars and any(k.startswith('maintenancebarrier:') for k in normalized):
        raise ValueError('Unexpected MaintenanceBarrier environment variables present')
    preflight.validate_runtime_connection(
        normalized.get('connectionstrings:database'), expected_host, manifest['database'],
    )
    return service, origin, barrier.strip_barrier_env_vars(raw_env)


def revalidate_transition(manifest, commitment, pf, *, render, lock_guard=None,
                          auth_bundle=None, main_verifier=None, image_verifier=None,
                          require_fresh_auth=False, expected_image=None,
                          expected_config_digest=None, expected_source_sha=None,
                          allow_barrier_vars=True):
    """Revalidate lock liveness, Render invariants, GitHub main/approval, and image digest."""
    if lock_guard is not None:
        lock_guard.assert_held()
    service, origin, base_env = validate_render_base_env(
        render, manifest, pf['endpoint_host'], allow_barrier_vars=allow_barrier_vars,
    )
    if require_fresh_auth and (auth_bundle is None or main_verifier is None or image_verifier is None):
        raise ValueError('Fresh GitHub main, release-approval, and image revalidation are required')
    target_sha = expected_source_sha or manifest['source_sha']
    if auth_bundle is not None:
        (main_verifier or verify_main)(target_sha, auth_bundle['gh_token'])
        preflight.validate_release_approval(
            auth_bundle['release_approval'], manifest, commitment,
            auth_bundle['issue_comments'], auth_bundle['inventories_complete'],
        )
    elif main_verifier is not None:
        main_verifier(target_sha, '')
    if image_verifier is not None:
        target_image = expected_image or manifest['candidate_image']
        target_digest = expected_config_digest or manifest['image_config_digest']
        if image_verifier(target_image, target_sha) != target_digest:
            raise ValueError('Candidate image config digest drifted since preflight')
    return service, origin, base_env


def _load_or_create_deploy_plan(ledger, manifest, commitment, bar, *, image, phase,
                                closed_phase, canary_duration_seconds, canary_expires_at, instant):
    plan_name = f'{phase}-plan'
    service_id = manifest['service']
    barrier_expires = barrier._parse_instant(bar['expires_at'])
    if instant >= barrier_expires:
        raise ValueError('Maintenance barrier expired before deployment')
    try:
        plan = ledger.read(plan_name)
    except FileNotFoundError:
        if canary_expires_at is not None:
            canary_expires = barrier._parse_instant(canary_expires_at)
            if canary_expires > barrier_expires:
                raise ValueError('Canary expiry exceeds active maintenance barrier window')
        else:
            canary_expires = min(barrier_expires, instant + timedelta(seconds=canary_duration_seconds))
        if instant >= canary_expires:
            raise ValueError('Insufficient barrier window remaining for scoped canary')
        canary_expires_iso = canary_expires.isoformat()
        try:
            existing_op = ledger.read(f'{phase}-operation')
        except FileNotFoundError:
            existing_op = None
        if existing_op is not None and existing_op.get('canary_expires_at') is not None:
            if canary_expires_at is not None and existing_op['canary_expires_at'] != canary_expires_iso:
                raise ValueError('Canary expiry mismatch with persisted deployment commitment')
            canary_expires_iso = existing_op['canary_expires_at']
        plan = {
            'commitment': commitment,
            'service_id': service_id,
            'image': image,
            'phase': phase,
            'closed_phase': closed_phase or f'{phase}-closed',
            'barrier_expires_at': bar['expires_at'],
            'canary_expires_at': canary_expires_iso,
            'closed_verified': False,
            'closed_deploy_id': None,
        }
        ledger.write(plan_name, plan)
        return plan
    if (plan.get('commitment') != commitment or plan.get('service_id') != service_id
            or plan.get('image') != image or plan.get('phase') != phase
            or plan.get('barrier_expires_at') != bar['expires_at']):
        raise ValueError('Persisted deployment plan does not match this release')
    persisted_canary = barrier._parse_instant(plan.get('canary_expires_at'))
    if canary_expires_at is not None and plan['canary_expires_at'] != canary_expires_at:
        raise ValueError('Canary expiry mismatch with persisted deployment commitment')
    if instant >= persisted_canary or persisted_canary > barrier_expires:
        raise ValueError('Persisted canary window expired; cannot mint a fresh expiry on retry')
    return plan


def _live_matches_image(render, service_id, image):
    if not hasattr(render, 'current'):
        return False
    live = [item for item in render.current(service_id) if item.get('status') == 'live']
    if len(live) != 1:
        return False
    try:
        validate_deploy(live[0], live[0]['id'], image)
        return True
    except (ValueError, KeyError, TypeError):
        return False


def deploy_two_stage_canary(ledger, manifest, commitment, contract, *, render, exec_sql,
                            image, phase, closed_phase=None, canary_duration_seconds=300,
                            canary_expires_at=None, now=None, session_app_name=None,
                            smoke_factory=Smoke, lock_guard=None):
    """Execute zero-deadlock two-stage deploy: closed (DB locked) -> verify -> unlock -> canary."""
    if not hasattr(render, 'deploy') or not hasattr(render, 'environment'):
        raise ValueError('Render deploy client is required for populated deployments')
    if smoke_factory is None:
        raise ValueError('Edge smoke verifier is required for populated deployments')
    if canary_expires_at is None and (
        type(canary_duration_seconds) is not int or not 30 <= canary_duration_seconds <= contract['max_duration_seconds']
    ):
        raise ValueError('canary_duration_seconds must be an integer between 30 and contract max_duration_seconds')
    instant = _utc_now(now)
    if lock_guard is not None:
        lock_guard.assert_held()
    bar = barrier.verify_barrier(
        ledger, render, exec_sql, contract, manifest,
        allow_canary=False, now=instant, session_app_name=session_app_name,
    )
    service_id = manifest['service']
    plan_name = f'{phase}-plan'
    plan = _load_or_create_deploy_plan(
        ledger, manifest, commitment, bar, image=image, phase=phase,
        closed_phase=closed_phase, canary_duration_seconds=canary_duration_seconds,
        canary_expires_at=canary_expires_at, instant=instant,
    )
    base_env = barrier.strip_barrier_env_vars(render.environment(service_id))
    closed_env = base_env | barrier.barrier_env_vars(contract, 'closed', plan['barrier_expires_at'])
    canary_env = base_env | barrier.barrier_env_vars(contract, 'canary', plan['canary_expires_at'])

    # Reconcile any existing Stage 2 operation BEFORE mutating Render or unlocking DB.
    canary_op = None
    if hasattr(render, 'check_deploy_preconditions'):
        canary_op = render.check_deploy_preconditions(service_id, image, canary_env, ledger, phase)
    else:
        try:
            canary_op = ledger.read(f'{phase}-operation')
        except FileNotFoundError:
            canary_op = None

    skip_closed = (
        plan.get('closed_verified') is True
        and canary_op is not None
        and _live_matches_image(render, service_id, image)
    )
    if not skip_closed:
        if lock_guard is not None:
            lock_guard.assert_held()
        db_locked = barrier._inspect_db_barrier(
            exec_sql, session_app_name=session_app_name, allow_runtime_connect=False,
        )
        if db_locked['runtime_can_login'] is not False or db_locked['runtime_has_connect'] is not False:
            raise ValueError('Runtime database role must remain locked during closed-mode bootstrap deploy')
        closed_deploy_id = render.deploy(service_id, image, closed_env, ledger, plan['closed_phase'])
        barrier._assert_live_deploy_digest(render, service_id, closed_deploy_id, image)
        service, origin = render.service(service_id)
        if service.get('suspended') != 'not_suspended':
            raise ValueError('Render failed to reach live closed-mode bootstrap deploy')
        verify_closed_edge(origin, smoke_factory=smoke_factory)
        still_locked = barrier._inspect_db_barrier(
            exec_sql, session_app_name=session_app_name, allow_runtime_connect=False,
        )
        if still_locked['runtime_can_login'] is not False or still_locked['runtime_has_connect'] is not False:
            raise ValueError('Runtime database role was unlocked prematurely before closed-mode verification')
        plan = plan | {'closed_verified': True, 'closed_deploy_id': closed_deploy_id}
        ledger.write(plan_name, plan)
    else:
        closed_deploy_id = plan.get('closed_deploy_id')

    # Stage 2: ONLY AFTER target image is proven live in closed mode (never pre-migration image).
    if lock_guard is not None:
        lock_guard.assert_held()
    if hasattr(render, 'check_deploy_preconditions'):
        render.check_deploy_preconditions(service_id, image, canary_env, ledger, phase)
    barrier._enable_runtime_db(exec_sql, session_app_name=session_app_name)
    canary_deploy_id = render.deploy(service_id, image, canary_env, ledger, phase)
    barrier._assert_live_deploy_digest(render, service_id, canary_deploy_id, image)
    service, origin = render.service(service_id)
    if service.get('suspended') != 'not_suspended':
        raise ValueError('Render failed to reach live canary deploy')
    verify_canary_edge(origin, smoke_factory=smoke_factory)
    updated = bar | {
        'state': 'canary',
        'deploy_id': canary_deploy_id,
        'closed_deploy_id': closed_deploy_id,
        'canary_mode': True,
        'canary_started_at': instant.isoformat(),
        'canary_expires_at': plan['canary_expires_at'],
        'render_suspended': False,
        'runtime_blocked': False,
    }
    ledger.write('barrier', updated)
    return canary_deploy_id, closed_deploy_id, plan['canary_expires_at']


def allocate_recovery_attempt(ledger, manifest, commitment, recovery_plan, *, now=None):
    """Allocate or resume an immutable, target-bound recovery attempt preserving original release history."""
    instant = _utc_now(now)
    target_sha = preflight.target_digest(manifest)
    try:
        history = ledger.read('recovery-history')
    except FileNotFoundError:
        history = {'commitment': commitment, 'target_sha256': target_sha, 'attempts': []}
    if history.get('commitment') != commitment or history.get('target_sha256') != target_sha:
        raise ValueError('Recovery history is bound to another release commitment')
    attempts = list(history.get('attempts') or [])
    if attempts and attempts[-1].get('status') == 'in_progress':
        active = attempts[-1]
        if (active.get('recovery_image') == recovery_plan['recovery_image']
                and active.get('mode') == recovery_plan['mode']
                and active.get('forward_fix_sha') == recovery_plan['forward_fix_sha']):
            return active
        raise ValueError('Prior recovery attempt is still in progress for another plan; reconcile before starting a new one')
    seq = len(attempts) + 1
    attempt_id = f'r{seq}-{secrets.token_hex(4)}'
    attempt = {
        'attempt_number': seq,
        'attempt_id': attempt_id,
        'commitment': commitment,
        'target_sha256': target_sha,
        'service_id': manifest['service'],
        'mode': recovery_plan['mode'],
        'recovery_image': recovery_plan['recovery_image'],
        'forward_fix_sha': recovery_plan['forward_fix_sha'],
        'closed_phase': f'recovery-{attempt_id}-closed',
        'canary_phase': f'recovery-{attempt_id}-canary',
        'release_phase': f'recovery-{attempt_id}-release',
        'status': 'in_progress',
        'started_at': instant.isoformat(),
    }
    attempts.append(attempt)
    ledger.write(f'recovery-attempt-{attempt_id}', attempt)
    ledger.write('recovery-history', history | {'attempts': attempts})
    return attempt


def complete_recovery_attempt(ledger, attempt, *, deploy_id, release_deploy_id, now=None):
    """Mark a recovery attempt completed in recovery-history without mutating original release files."""
    instant = _utc_now(now)
    history = ledger.read('recovery-history')
    updated = attempt | {
        'status': 'completed',
        'deploy_id': deploy_id,
        'release_deploy_id': release_deploy_id,
        'completed_at': instant.isoformat(),
    }
    attempts = [updated if item.get('attempt_id') == attempt['attempt_id'] else item
                for item in history.get('attempts', [])]
    ledger.write(f"recovery-attempt-{attempt['attempt_id']}", updated)
    ledger.write('recovery-history', history | {'attempts': attempts})
    return updated


def owner_env_from_os(manifest, owner_role):
    return {
        'PGHOST': os.environ['GOLDTECH_OWNER_PGHOST'], 'PGPORT': '5432',
        'PGDATABASE': manifest['database'], 'PGUSER': owner_role,
        'PGPASSWORD': os.environ['GOLDTECH_OWNER_PGPASSWORD'],
        'PGSSLMODE': 'verify-full', 'PGSSLROOTCERT': 'system',
        'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable',
    }


def build_render_inventory(render, service_id, load_deploys_fn):
    svc, _ = render.service(service_id)
    deploys, deploys_ok = load_deploys_fn(render, service_id)
    return {
        'service': svc, 'environment': render.environment(service_id), 'deployments': deploys,
        'inventory': {'deployments_complete': deploys_ok, 'domains_complete': True, 'domains': [],
                      'environment_groups_complete': True, 'linked_environment_groups': [],
                      'secret_files_complete': True, 'secret_files': []},
    }


def build_cli_parser():
    parser = argparse.ArgumentParser(description='Populated incremental Neon & Render operator CLI')
    parser.add_argument('command', choices=['preflight', 'backup', 'migrate', 'deploy', 'verify', 'complete', 'recover'])
    parser.add_argument('--state-root', required=True, type=Path)
    parser.add_argument('--release', required=True)
    parser.add_argument('--key', required=True, type=Path)
    parser.add_argument('--manifest', required=True, type=Path)
    parser.add_argument('--barrier-contract', required=True, type=Path)
    parser.add_argument('--recovery-plan', required=True, type=Path)
    parser.add_argument('--confirm-commitment', required=True)
    parser.add_argument('--archive', type=Path)
    parser.add_argument('--recovery-key', type=Path)
    parser.add_argument('--canary-credentials', type=Path)
    parser.add_argument('--rehearsal-run', type=int)
    parser.add_argument('--schema-approval-comment', type=int)
    parser.add_argument('--release-approval-comment', type=int)
    return parser

