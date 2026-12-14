"""Decrypt, restore, and verify a populated Goldtech backup inside isolated PostgreSQL 18."""
import json
import re
import secrets
import subprocess

from infra.cloud import populated_backup as backup
from infra.cloud import populated_snapshot as snapshot_mod
from infra.cloud.populated_snapshot import (
    REQUIRED_SEQUENCES,
    REQUIRED_TABLES,
    RUNTIME_PRIVILEGE_MATRIX,
    capture_snapshot,
    compare_snapshots,
    quote_ident as _quote_ident,
    verify_seed_target_marker,
)

POSTGRES = 'postgres:18.4-alpine@sha256:9a8afca54e7861fd90fab5fdf4c42477a6b1cb7d293595148e674e0a3181de15'
DATABASE = 'goldtech_synthetic'
OWNER = 'goldtech_synthetic_owner'
RUNTIME = 'goldtech_runtime'
AUDIT_TABLES = (
    'Events', 'SecurityEvents', 'Diagnoses', 'DraftOrigins',
    'AssetHistory', 'AssetInspections', 'ComponentChanges', 'ProductServiceEvents',
)
REQUIRED_ACL_CHECKS = frozenset({
    'database_owner_ok',
    'objects_owned_by_owner',
    'runtime_attributes_ok',
    'runtime_not_privileged_member',
    'public_schema_hardened',
    'migrations_history_readonly',
    'audit_tables_append_only',
    'table_privilege_matrix_ok',
    'sequence_privileges_ok',
    'default_acl_clean',
    'public_privileges_revoked',
    'operations_schema_hardened',
})
NEON_SYSTEM_ROLES = frozenset({'neon_superuser', 'cloud_admin', 'neon_service', 'web_access', 'neon_monitoring'})
_IDENT = r'(?:"[A-Za-z_][A-Za-z0-9_]*"|[A-Za-z_][A-Za-z0-9_]*)'
_RESTRICT_RE = re.compile(r'^\\(?:un)?restrict [A-Za-z0-9]+$')
_SAFE_SET_RE = re.compile(
    r"^SET (?:default_transaction_read_only = off|client_encoding = 'UTF8'|standard_conforming_strings = on)$"
)
_CREATE_ROLE_RE = re.compile(rf'^CREATE ROLE ({_IDENT})$')
_ALTER_ROLE_RE = re.compile(rf'^ALTER ROLE ({_IDENT}) WITH ([A-Z0-9_ -]+)$')
_ALTER_ROLE_CFG_RE = re.compile(rf'^ALTER ROLE ({_IDENT})(?: IN DATABASE ({_IDENT}))? SET ([a-z_]+) TO (.+)$')
_GRANT_ROLE_RE = re.compile(
    rf'^GRANT ({_IDENT}) TO ({_IDENT})(?: WITH [A-Z, ]+)?(?: GRANTED BY ({_IDENT}))?$'
)
_RUNTIME_FLAGS = frozenset({
    'NOSUPERUSER', 'NOINHERIT', 'NOCREATEROLE', 'NOCREATEDB',
    'LOGIN', 'NOLOGIN', 'NOREPLICATION', 'NOBYPASSRLS',
})
_OWNER_FLAGS = _RUNTIME_FLAGS | frozenset({'INHERIT', 'CREATEROLE', 'CREATEDB', 'REPLICATION', 'BYPASSRLS'})
_SAFE_ROLE_PARAMS = frozenset({'statement_timeout', 'idle_in_transaction_session_timeout', 'timezone', 'TimeZone'})


def _unquote_ident(token):
    return token[1:-1] if token.startswith('"') and token.endswith('"') else token.lower()


def _parse_role_flags(clause, allowed):
    tokens = clause.split()
    i = 0
    out = []
    while i < len(tokens):
        token = tokens[i]
        if token == 'CONNECTION' and i + 2 < len(tokens) and tokens[i + 1] == 'LIMIT':
            limit = tokens[i + 2]
            if not re.fullmatch(r'-?[0-9]+', limit):
                raise ValueError('Invalid role connection limit in roles.sql')
            out.extend(['CONNECTION', 'LIMIT', limit])
            i += 3
            continue
        if token not in allowed:
            raise ValueError('Disallowed role attribute in roles.sql')
        out.append(token)
        i += 1
    if not out:
        raise ValueError('Empty role attribute list in roles.sql')
    return out


def sanitize_roles_sql(roles_bytes):
    """Parse pg_dumpall --roles-only output safely for isolated PG 18 restoration."""
    if not isinstance(roles_bytes, bytes) or not roles_bytes or b'\x00' in roles_bytes:
        raise ValueError('Invalid roles.sql payload')
    try:
        text = roles_bytes.decode('utf-8')
    except UnicodeDecodeError:
        raise ValueError('roles.sql must be valid UTF-8') from None
    cleaned_lines = []
    for raw_line in text.splitlines():
        stripped = raw_line.strip()
        if not stripped or stripped.startswith('--'):
            continue
        if stripped.startswith('\\'):
            if _RESTRICT_RE.fullmatch(stripped):
                continue
            raise ValueError('Unsupported psql command in roles.sql')
        cleaned_lines.append(stripped)
    body = '\n'.join(cleaned_lines)
    if not body:
        raise ValueError('roles.sql contains no statements')
    if not body.endswith(';'):
        raise ValueError('Unterminated statement in roles.sql')
    statements = [part.strip() for part in body[:-1].split(';') if part.strip()]
    output, created, runtime_can_login = [], set(), None
    for stmt in statements:
        if re.search(r'\bPASSWORD\b', stmt, re.IGNORECASE):
            raise ValueError('roles.sql must not contain role passwords')
        if _SAFE_SET_RE.fullmatch(stmt):
            continue
        if match := _CREATE_ROLE_RE.fullmatch(stmt):
            role = _unquote_ident(match.group(1))
            if role == 'postgres' or role.startswith('pg_'):
                continue
            if role in created:
                raise ValueError('Duplicate CREATE ROLE in roles.sql')
            created.add(role)
            if role in (OWNER, RUNTIME):
                output.append(f'CREATE ROLE {_quote_ident(role)};')
            else:
                output.append(
                    f'CREATE ROLE {_quote_ident(role)} NOLOGIN NOSUPERUSER '
                    'NOINHERIT NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;'
                )
            continue
        if match := _ALTER_ROLE_RE.fullmatch(stmt):
            role = _unquote_ident(match.group(1))
            if role == 'postgres' or role.startswith('pg_') or role in NEON_SYSTEM_ROLES:
                continue
            if role == RUNTIME:
                flags = _parse_role_flags(match.group(2), _RUNTIME_FLAGS)
                runtime_can_login = 'LOGIN' in flags and 'NOLOGIN' not in flags
                output.append(f'ALTER ROLE {_quote_ident(role)} WITH ' + ' '.join(flags) + ';')
            elif role == OWNER:
                flags = _parse_role_flags(match.group(2), _OWNER_FLAGS)
                output.append(f'ALTER ROLE {_quote_ident(role)} WITH ' + ' '.join(flags) + ';')
            continue
        if match := _ALTER_ROLE_CFG_RE.fullmatch(stmt):
            role, param = _unquote_ident(match.group(1)), match.group(3)
            if role == 'postgres' or role.startswith('pg_') or role in NEON_SYSTEM_ROLES:
                continue
            if param not in _SAFE_ROLE_PARAMS:
                raise ValueError('Disallowed role configuration parameter in roles.sql')
            continue
        if match := _GRANT_ROLE_RE.fullmatch(stmt):
            granted, member = _unquote_ident(match.group(1)), _unquote_ident(match.group(2))
            if member == RUNTIME:
                raise ValueError('Runtime role must not be granted membership in other roles')
            if member == 'postgres' or member.startswith('pg_') or granted == 'postgres' or granted.startswith('pg_'):
                continue
            if member == OWNER and granted in created:
                output.append(f'GRANT {_quote_ident(granted)} TO {_quote_ident(member)};')
            continue
        raise ValueError('Disallowed statement in roles.sql')
    if OWNER not in created or RUNTIME not in created:
        raise ValueError('roles.sql must define both owner and runtime roles')
    return ('\n'.join(output) + '\n').encode('utf-8'), {
        'roles_created': sorted(created),
        'runtime_can_login': runtime_can_login,
    }


def _docker_run(args, label, *, data=None, timeout=180):
    try:
        return subprocess.run(args, check=True, capture_output=True, input=data, timeout=timeout).stdout
    except (subprocess.SubprocessError, OSError):
        raise ValueError(f'{label} failed') from None


def _container_sql(container_id, query, *, user='postgres', database=DATABASE, app_name=None):
    env_args = ['-e', f'PGAPPNAME={app_name}'] if app_name else []
    return _docker_run(
        ['docker', 'exec', '-i', *env_args, container_id, 'psql', '-XqAt', '-v', 'ON_ERROR_STOP=1',
         '-U', user, '-d', database],
        'Isolated PostgreSQL query',
        data=query.encode('utf-8'),
    ).decode('utf-8').strip()


def verify_roles_and_acls(exec_sql, *, require_login=True, require_connect=True):
    """Verify database/object ownership, least-privilege role flags, memberships, and full ACL matrix."""
    audit_values = ','.join(f"('{table}')" for table in AUDIT_TABLES)
    matrix_values = ','.join(
        f"('{name}', {str(sel).lower()}, {str(ins).lower()}, {str(upd).lower()}, {str(del_).lower()})"
        for name, sel, ins, upd, del_ in RUNTIME_PRIVILEGE_MATRIX
    )
    seq_values = ','.join(f"'{seq}'" for seq in REQUIRED_SEQUENCES)
    login_check = 'AND r.rolcanlogin' if require_login else ''
    connect_check = f"AND has_database_privilege('{RUNTIME}', '{DATABASE}', 'CONNECT')" if require_connect else ''
    query = f"""
        SELECT json_build_object(
            'database_owner_ok', (
                SELECT pg_get_userbyid(datdba) = '{OWNER}' FROM pg_database WHERE datname = '{DATABASE}'
            ),
            'objects_owned_by_owner', NOT EXISTS (
                SELECT 1 FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname IN ('public', 'goldtech_operations')
                  AND c.relkind IN ('r', 'p', 'S', 'v', 'm', 'f')
                  AND pg_get_userbyid(c.relowner) <> '{OWNER}'
            ),
            'runtime_attributes_ok', EXISTS (
                SELECT 1 FROM pg_roles r
                WHERE r.rolname = '{RUNTIME}'
                  AND NOT (r.rolsuper OR r.rolinherit OR r.rolcreatedb OR r.rolcreaterole
                           OR r.rolreplication OR r.rolbypassrls)
                  {login_check}
            ),
            'runtime_not_privileged_member', (
                NOT EXISTS (
                    SELECT 1 FROM pg_auth_members m
                    JOIN pg_roles r ON r.oid = m.member
                    WHERE r.rolname = '{RUNTIME}'
                )
            ),
            'public_schema_hardened', (
                NOT has_schema_privilege('public', 'public', 'CREATE')
                AND NOT has_schema_privilege('{RUNTIME}', 'public', 'CREATE')
                AND has_schema_privilege('{RUNTIME}', 'public', 'USAGE')
                AND NOT has_database_privilege('public', '{DATABASE}', 'CONNECT')
                AND NOT has_database_privilege('public', '{DATABASE}', 'TEMPORARY')
                AND NOT has_database_privilege('{RUNTIME}', '{DATABASE}', 'CREATE')
                AND NOT has_database_privilege('{RUNTIME}', '{DATABASE}', 'TEMPORARY')
                {connect_check}
            ),
            'migrations_history_readonly', (
                has_table_privilege('{RUNTIME}', 'public."__EFMigrationsHistory"', 'SELECT')
                AND NOT has_table_privilege('{RUNTIME}', 'public."__EFMigrationsHistory"',
                                            'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
            ),
            'audit_tables_append_only', NOT EXISTS (
                SELECT 1 FROM (VALUES {audit_values}) AS audit(name)
                WHERE NOT has_table_privilege('{RUNTIME}', format('public.%I', name), 'SELECT')
                   OR NOT has_table_privilege('{RUNTIME}', format('public.%I', name), 'INSERT')
                   OR has_table_privilege('{RUNTIME}', format('public.%I', name),
                                          'UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
            ),
            'table_privilege_matrix_ok', (
                NOT EXISTS (
                    SELECT 1 FROM (VALUES {matrix_values}) AS m(name, sel, ins, upd, del)
                    WHERE to_regclass(format('public.%I', m.name)) IS NULL
                       OR has_table_privilege('{RUNTIME}', format('public.%I', m.name), 'SELECT') IS DISTINCT FROM m.sel
                       OR has_table_privilege('{RUNTIME}', format('public.%I', m.name), 'INSERT') IS DISTINCT FROM m.ins
                       OR has_table_privilege('{RUNTIME}', format('public.%I', m.name), 'UPDATE') IS DISTINCT FROM m.upd
                       OR has_table_privilege('{RUNTIME}', format('public.%I', m.name), 'DELETE') IS DISTINCT FROM m.del
                       OR has_table_privilege('{RUNTIME}', format('public.%I', m.name), 'TRUNCATE,REFERENCES,TRIGGER')
                )
                AND NOT EXISTS (
                    SELECT 1 FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
                      AND c.relname NOT IN (SELECT name FROM (VALUES {matrix_values}) AS m(name, sel, ins, upd, del))
                      AND CASE WHEN c.relkind IN ('r', 'p')
                               THEN has_table_privilege('{RUNTIME}', c.oid,
                                                        'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                               ELSE false END
                )
            ),
            'sequence_privileges_ok', (
                NOT EXISTS (
                    SELECT 1 FROM unnest(ARRAY[{seq_values}]) AS seq(name)
                    WHERE to_regclass(format('public.%I', seq.name)) IS NULL
                       OR NOT has_sequence_privilege('{RUNTIME}', format('public.%I', seq.name), 'USAGE')
                       OR has_sequence_privilege('{RUNTIME}', format('public.%I', seq.name), 'SELECT,UPDATE')
                )
                AND NOT EXISTS (
                    SELECT 1 FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'public' AND c.relkind = 'S'
                      AND c.relname NOT IN ({seq_values})
                      AND CASE WHEN c.relkind = 'S'
                               THEN has_sequence_privilege('{RUNTIME}', c.oid, 'USAGE,SELECT,UPDATE')
                               ELSE false END
                )
            ),
            'default_acl_clean', NOT EXISTS (
                SELECT 1 FROM pg_default_acl d
                CROSS JOIN LATERAL aclexplode(d.defaclacl) a
                WHERE a.grantee = 0 OR a.grantee = '{RUNTIME}'::regrole
            ),
            'public_privileges_revoked', (
                NOT EXISTS (
                    SELECT 1 FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname IN ('public', 'goldtech_operations') AND c.relkind IN ('r', 'p')
                      AND CASE WHEN c.relkind IN ('r', 'p')
                               THEN has_table_privilege('public', c.oid,
                                                        'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                               ELSE false END
                )
                AND NOT EXISTS (
                    SELECT 1 FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname IN ('public', 'goldtech_operations') AND c.relkind = 'S'
                      AND CASE WHEN c.relkind = 'S'
                               THEN has_sequence_privilege('public', c.oid, 'USAGE,SELECT,UPDATE')
                               ELSE false END
                )
            ),
            'operations_schema_hardened', (
                to_regnamespace('goldtech_operations') IS NOT NULL
                AND to_regclass('goldtech_operations.seed_target') IS NOT NULL
                AND NOT has_schema_privilege('public', 'goldtech_operations', 'USAGE,CREATE')
                AND NOT has_schema_privilege('{RUNTIME}', 'goldtech_operations', 'CREATE')
                AND CASE WHEN to_regclass('goldtech_operations.seed_target') IS NOT NULL THEN (
                    length(trim(coalesce((xpath('/table/row/marker/text()', query_to_xml(
                        'SELECT marker FROM goldtech_operations.seed_target WHERE singleton', false, false, ''
                    )))[1]::text, ''))) > 0
                    AND NOT has_table_privilege('{RUNTIME}', 'goldtech_operations.seed_target',
                                                'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                ) ELSE false END
            )
        )::text;
    """
    checks = json.loads(exec_sql(query))
    if not isinstance(checks, dict) or not REQUIRED_ACL_CHECKS <= set(checks):
        raise ValueError('Role/ACL verification payload is incomplete')
    failed = [name for name, ok in checks.items() if ok is not True]
    if failed:
        raise ValueError('Role/ACL verification failed: ' + ', '.join(sorted(failed)))
    acl_raw = exec_sql(f"""
        SELECT coalesce(json_agg(row_to_json(x) ORDER BY x.name), '[]'::json)::text
        FROM (
            SELECT c.relname AS name,
                   pg_get_userbyid(c.relowner) AS owner,
                   has_table_privilege('{RUNTIME}', c.oid, 'SELECT') AS can_select,
                   has_table_privilege('{RUNTIME}', c.oid, 'INSERT') AS can_insert,
                   has_table_privilege('{RUNTIME}', c.oid, 'UPDATE') AS can_update,
                   has_table_privilege('{RUNTIME}', c.oid, 'DELETE') AS can_delete,
                   has_table_privilege('{RUNTIME}', c.oid, 'TRUNCATE') AS can_truncate,
                   has_table_privilege('{RUNTIME}', c.oid, 'REFERENCES') AS can_references,
                   has_table_privilege('{RUNTIME}', c.oid, 'TRIGGER') AS can_trigger
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
        ) x;
    """)
    return {'checks': checks, 'table_acls': json.loads(acl_raw)}


def verify_preservation(before, exec_sql, expected_before, expected_after, *,
                        require_login=False, require_connect=False, allow_sequence_advance=False):
    return snapshot_mod.verify_preservation(
        before, exec_sql, expected_before, expected_after,
        verify_acls_fn=verify_roles_and_acls,
        require_login=require_login, require_connect=require_connect,
        allow_sequence_advance=allow_sequence_advance,
    )


def verify_canary_preservation(before_canary, exec_sql, expected_after, canary_ticket_ids, *,
                               require_login=True, require_connect=True,
                               canary_accounts=None, allowed_canary_operations=None):
    return snapshot_mod.verify_canary_preservation(
        before_canary, exec_sql, expected_after, canary_ticket_ids,
        verify_acls_fn=verify_roles_and_acls,
        require_login=require_login, require_connect=require_connect,
        canary_accounts=canary_accounts,
        allowed_canary_operations=allowed_canary_operations,
    )


def verify_restore(archive, key, binding, *, expected_snapshot=None, expected_acls=None,
                   require_login=False, require_connect=False):
    """Decrypt target-bound archive and verify full restore with roles, ownership, and ACLs."""
    database_dump, roles_sql = backup.open_bundle(archive, key, binding)
    sanitized_roles, role_meta = sanitize_roles_sql(roles_sql)
    nonce = secrets.token_hex(16)
    name = 'goldtech-populated-restore-' + nonce
    label = 'org.goldtech.populated-restore'
    container_id = None
    try:
        created = _docker_run(
            ['docker', 'create', '--name', name, '--label', f'{label}={nonce}',
             '--network', 'none', '-e', 'POSTGRES_HOST_AUTH_METHOD=trust', POSTGRES],
            'Create isolated populated restore container',
        ).decode('ascii').strip()
        if not re.fullmatch(r'[0-9a-f]{64}', created):
            raise ValueError('Restore container returned an invalid ID')
        container_id = created
        _docker_run(['docker', 'start', container_id], 'Start isolated populated restore container')
        _docker_run(
            ['docker', 'exec', container_id, 'sh', '-ec',
             'for i in $(seq 1 30); do pg_isready -h 127.0.0.1 -U postgres >/dev/null && exit 0; sleep 1; done; exit 1'],
            'Wait for isolated restore PostgreSQL readiness',
        )
        _docker_run(
            ['docker', 'exec', '-i', container_id, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres'],
            'Reconstruct roles from roles.sql',
            data=sanitized_roles,
        )
        connect_grant = f'GRANT CONNECT ON DATABASE {DATABASE} TO {RUNTIME};' if require_connect else ''
        bootstrap_sql = (
            f'CREATE DATABASE {DATABASE} OWNER {OWNER};\n'
            f'REVOKE CONNECT, TEMPORARY ON DATABASE {DATABASE} FROM PUBLIC;\n'
            f'{connect_grant}\n'
        ).encode('utf-8')
        _docker_run(
            ['docker', 'exec', '-i', container_id, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres'],
            'Create isolated target database',
            data=bootstrap_sql,
        )
        _docker_run(
            ['docker', 'exec', '-i', container_id, 'pg_restore', '--exit-on-error',
             '-U', 'postgres', '-d', DATABASE],
            'Restore database dump with ownership and ACLs',
            data=database_dump,
            timeout=600,
        )
        exec_sql = lambda q: _container_sql(container_id, q)
        acls = verify_roles_and_acls(exec_sql, require_login=require_login, require_connect=require_connect)
        snapshot = capture_snapshot(exec_sql)
        if expected_snapshot is not None:
            compare_snapshots(expected_snapshot, snapshot,
                              source_acls=expected_acls, restored_acls=acls)
        return {
            'verified': True,
            'roles_restored': True,
            'ownership_and_acls_restored': True,
            'role_metadata': role_meta,
            'snapshot': snapshot,
            'acls': acls,
        }
    finally:
        if container_id is None:
            try:
                matches = _docker_run(
                    ['docker', 'ps', '-aq', '--no-trunc', '--filter', f'label={label}={nonce}'],
                    'Find isolated restore container',
                ).decode('ascii').splitlines()
                if len(matches) == 1 and re.fullmatch(r'[0-9a-f]{64}', matches[0]):
                    container_id = matches[0]
            except ValueError:
                pass
        if container_id is not None:
            _docker_run(['docker', 'rm', '-fv', container_id], 'Remove isolated restore container')


def invalidate_restored_credentials_and_sessions(exec_sql):
    """ACC-12 post-restore invalidation: revoke active recovery/activation credentials, purge sessions,
    and rotate affected user security stamps so a backup restore can never resurrect stale tokens/codes."""
    query = """
        WITH affected_creds AS (
            UPDATE public."AccountCredentials"
            SET "RevokedAt" = NOW()
            WHERE "ConsumedAt" IS NULL AND "RevokedAt" IS NULL
            RETURNING "TargetUserId"
        ),
        affected_sessions AS (
            DELETE FROM public."Sessions"
            RETURNING "UserId"
        ),
        affected_users AS (
            SELECT DISTINCT uid FROM (
                SELECT "TargetUserId" AS uid FROM affected_creds
                UNION
                SELECT "UserId" AS uid FROM affected_sessions
            ) u
        ),
        rotated AS (
            UPDATE public."AspNetUsers" u
            SET "SecurityStamp" = replace(gen_random_uuid()::text, '-', ''),
                "ConcurrencyStamp" = gen_random_uuid()::text,
                "AccountVersion" = u."AccountVersion" + 1
            FROM affected_users a
            WHERE u."Id" = a.uid
            RETURNING u."Id"
        )
        SELECT json_build_object(
            'revoked_credentials', (SELECT count(*) FROM affected_creds),
            'deleted_sessions', (SELECT count(*) FROM affected_sessions),
            'rotated_users', (SELECT count(*) FROM rotated)
        )::text;
    """
    result = json.loads(exec_sql(query))
    if not isinstance(result, dict):
        raise ValueError('Post-restore invalidation did not return structured counts')
    return result
