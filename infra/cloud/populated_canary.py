"""Authenticated HTTP canary probe and reviewed forward-fix runner for populated releases."""
import json
from pathlib import Path
import re
import secrets

from infra.cloud import populated_backup as backup
from infra.cloud import populated_restore as restore
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.populated_barrier_contract import validate_contract
from infra.cloud.populated_recovery import (
    apply_ef_migration,
    check_clean_checkout,
    repo_migrations,
    validate_recovery_plan,
)
from infra.cloud.render_release import Smoke, validate_ingress_headers

_CRED_REQUIRED = frozenset({'account', 'bearer_token'})
_CRED_OPTIONAL = frozenset({'session_cookie', 'non_canary_bearer_token', 'non_canary_ticket_id'})
_UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
_DEFAULT_NON_CANARY_TICKET = '00000000-0000-4000-8000-000000000000'


def validate_canary_credentials(creds, contract):
    """Validate private pre-issued canary session credentials bound to the barrier contract."""
    validate_contract(contract)
    if not isinstance(creds, dict):
        raise ValueError('Canary credentials payload must be a JSON object')
    keys = set(creds)
    if not _CRED_REQUIRED <= keys or keys - (_CRED_REQUIRED | _CRED_OPTIONAL):
        raise ValueError('Canary credentials contain missing or unexpected fields')
    account = creds['account']
    token = creds['bearer_token']
    if (not isinstance(account, str) or account not in contract['canary_accounts']
            or not isinstance(token, str) or not token.strip() or any(c in token for c in '\r\n')):
        raise ValueError('Invalid canary account or bearer token')
    for opt in ('session_cookie', 'non_canary_bearer_token'):
        if opt in creds and creds[opt] is not None:
            val = creds[opt]
            if not isinstance(val, str) or not val.strip() or any(c in val for c in '\r\n'):
                raise ValueError(f'Invalid {opt} in canary credentials')
    non_canary_tid = creds.get('non_canary_ticket_id') or _DEFAULT_NON_CANARY_TICKET
    if (not isinstance(non_canary_tid, str) or not _UUID_RE.fullmatch(non_canary_tid)
            or non_canary_tid in contract['canary_ticket_ids']):
        raise ValueError('non_canary_ticket_id must be a valid UUID outside canary_ticket_ids')
    return {
        'account': account,
        'bearer_token': token,
        'session_cookie': creds.get('session_cookie'),
        'non_canary_bearer_token': creds.get('non_canary_bearer_token'),
        'non_canary_ticket_id': non_canary_tid,
    }


def read_canary_credentials(path, contract):
    """Read and validate private mode-0600 canary credentials file."""
    with backup.open_private_input(Path(path)) as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError('Canary credentials file is too large')
    creds = json.loads(raw, object_pairs_hook=unique_fields)
    return validate_canary_credentials(creds, contract)


def _assert_barrier_503(headers, problem, label):
    if (headers.get('Content-Type', '').split(';', 1)[0] != 'application/problem+json'
            or not isinstance(problem, dict) or problem.get('status') != 503
            or problem.get('code') != 'maintenance_barrier'):
        raise ValueError(f'Expected 503 maintenance_barrier on {label}')


def _resolve_canary_user_id(exec_sql, account):
    if not isinstance(account, str) or not re.fullmatch(r'[A-Za-z0-9._@+-]{3,128}', account):
        raise ValueError('Invalid canary account identifier')
    escaped = account.replace("'", "''")
    uid = exec_sql(
        'SELECT "Id"::text FROM public."AspNetUsers" '
        f"WHERE \"NormalizedUserName\" = upper('{escaped}') AND \"Enabled\" = true LIMIT 1;"
    ).strip()
    if not _UUID_RE.fullmatch(uid.casefold()):
        raise ValueError('Designated canary account is missing or disabled in AspNetUsers')
    return uid


def build_http_canary_probe(credentials, *, smoke_factory=Smoke, require_strict_csp=False,
                            expected_user_id=None, exec_sql=None):
    """Build a fail-closed authenticated HTTP canary probe exercising reads, writes, and 503 denials."""

    def probe(origin, contract):
        creds = validate_canary_credentials(credentials, contract)
        target_uid = expected_user_id
        if target_uid is not None:
            if not isinstance(target_uid, str) or not _UUID_RE.fullmatch(target_uid.casefold()):
                raise ValueError('expected_user_id must be a valid UUID')
        elif exec_sql is not None:
            target_uid = _resolve_canary_user_id(exec_sql, creds['account'])
        smoke = smoke_factory(origin)
        # 1. Live security headers and unauthenticated maintenance barrier responses
        headers, _ = smoke.call('/', {200})
        validate_ingress_headers(headers, require_strict_csp=require_strict_csp, suffix=' during canary probe')
        p_hdrs, p_body = smoke.call('/api/v1/auth/login', {503}, payload={'username': creds['account'], 'password': 'x'})
        _assert_barrier_503(p_hdrs, p_body, '/api/v1/auth/login')
        p_hdrs, p_body = smoke.call('/api/v1/tickets', {503})
        _assert_barrier_503(p_hdrs, p_body, 'unauthenticated /api/v1/tickets')

        # 2. Authenticated canary Bearer session check
        auth_headers = {'Authorization': 'Bearer ' + creds['bearer_token']}
        try:
            _, me = smoke.call('/api/v1/auth/me', {200}, headers=auth_headers)
            if not isinstance(me, dict):
                raise ValueError('Canary /api/v1/auth/me did not return an authenticated identity')
            identities = {
                str(me.get(k, '')).casefold()
                for k in ('username', 'userName', 'email', 'Email') if me.get(k)
            }
            me_id = str(me.get('id', '')).casefold() if me.get('id') else ''
            matched_name = creds['account'].casefold() in identities
            matched_uid = bool(target_uid and me_id and me_id == target_uid.casefold())
            if (identities and not matched_name) or (target_uid and me_id and not matched_uid) or not (matched_name or matched_uid):
                raise ValueError('Authenticated canary session does not match designated canary account')

            # Optional cookie + CSRF enforcement verification
            if creds['session_cookie']:
                cookie_headers = {'Cookie': creds['session_cookie']}
                _, csrf = smoke.call('/api/v1/auth/csrf', {200}, headers=cookie_headers)
                if not isinstance(csrf, dict) or not isinstance(csrf.get('token'), str) or not csrf['token']:
                    raise ValueError('Canary /api/v1/auth/csrf did not return a valid CSRF token')
                # Cookie mutation without X-CSRF-TOKEN must be rejected (400/403)
                smoke.call(
                    f"/api/v1/tickets/{contract['canary_ticket_ids'][0]}/worklogs",
                    {400, 403}, payload={'text': 'csrf-check'},
                    headers=cookie_headers | {'Origin': origin},
                )

            # 3. Authorized canary reads per contract
            canary_tid = contract['canary_ticket_ids'][0]
            ops = set(contract['allowed_canary_operations'])
            ticket_version = None
            if 'read_ticket' in ops:
                t_hdrs, ticket = smoke.call(f'/api/v1/tickets/{canary_tid}', {200}, headers=auth_headers)
                if isinstance(ticket, dict) and ticket.get('version') is not None:
                    ticket_version = str(ticket['version'])
                elif t_hdrs.get('ETag'):
                    ticket_version = t_hdrs['ETag'].strip('"')
                smoke.call(f'/api/v1/tickets/{canary_tid}/history', {200}, headers=auth_headers)
                smoke.call(f'/api/v1/tickets/{canary_tid}/diagnosis', {200, 204}, headers=auth_headers)
            if 'read_asset' in ops:
                smoke.call('/api/v1/assets', {200}, headers=auth_headers)
            if 'read_rma' in ops:
                smoke.call('/api/v1/product-service-cases', {200}, headers=auth_headers)

            # 4. Authorized canary write (idempotent worklog on designated fictional ticket)
            if 'record_work_log' in ops:
                write_headers = auth_headers | {
                    'Idempotency-Key': 'goldtech-canary-' + secrets.token_hex(8),
                    'If-Match': f'"{ticket_version or 1}"',
                }
                smoke.call(
                    f'/api/v1/tickets/{canary_tid}/worklogs', {200, 201},
                    payload={'text': 'Synthetic staging release canary verification work log'},
                    headers=write_headers,
                )

            # 5. Non-canary resource, route, and non-canary user denial (503 maintenance_barrier)
            non_canary_tid = creds['non_canary_ticket_id']
            for label, path, payload, hdrs in (
                ('non-canary ticket', f'/api/v1/tickets/{non_canary_tid}', None, auth_headers),
                ('ticket list route', '/api/v1/tickets', None, auth_headers),
                ('create ticket route', '/api/v1/tickets', {'title': 'Blocked', 'description': 'Blocked'}, auth_headers),
            ):
                d_hdrs, d_body = smoke.call(path, {503}, payload=payload, headers=hdrs)
                _assert_barrier_503(d_hdrs, d_body, label)
            if creds['non_canary_bearer_token']:
                other_hdrs = {'Authorization': 'Bearer ' + creds['non_canary_bearer_token']}
                d_hdrs, d_body = smoke.call(f'/api/v1/tickets/{canary_tid}', {503}, headers=other_hdrs)
                _assert_barrier_503(d_hdrs, d_body, 'non-canary user access')
        finally:
            # 6. Clean session logout (or confirm maintenance barrier 503 if logout blocked during canary)
            try:
                status = smoke.call('/api/v1/auth/logout', {204, 503}, payload={}, headers=auth_headers,
                                    return_status=True)
                if status == 204:
                    smoke.call('/api/v1/auth/me', {401, 503}, headers=auth_headers)
            except TypeError:
                smoke.call('/api/v1/auth/logout', {204, 503}, payload={}, headers=auth_headers)

    return probe


def build_forward_fix_runner(owner_env, exec_sql, manifest, recovery_plan, *,
                             root, migration_runner=apply_ef_migration):
    """Build a reviewed, target-bound forward-fix migration runner (never runs arbitrary shell)."""
    validate_recovery_plan(recovery_plan, manifest)
    if recovery_plan['mode'] != 'forward-fix':
        raise ValueError('Forward-fix runner requires recovery_plan mode=forward-fix')

    def run_forward_fix(recovery_image, plan):
        validate_recovery_plan(plan, manifest)
        if plan['mode'] != 'forward-fix' or recovery_image != plan['recovery_image']:
            raise ValueError('Forward-fix recovery image does not match the approved recovery plan')
        check_clean_checkout(root, plan['forward_fix_sha'])
        before = restore.capture_snapshot(exec_sql)
        live_history = before['migrations']
        available = repo_migrations(root)
        if not live_history or not available or available[:len(live_history)] != live_history:
            raise ValueError('Forward-fix repository migrations do not extend live database history')
        if len(available) > len(live_history):
            migration_runner(
                recovery_image, owner_env, exec_sql=exec_sql,
                operation='populated-forward-fix',
                expected_before=live_history, expected_after=available,
            )
            restore.verify_preservation(
                before, exec_sql, live_history, available,
                require_login=False, require_connect=False,
            )
        else:
            restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)

    return run_forward_fix
