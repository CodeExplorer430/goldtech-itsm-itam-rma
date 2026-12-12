"""Decrypt, restore, and verify a populated Goldtech backup inside isolated PostgreSQL 18."""
import hashlib
import json
import re
import secrets
import subprocess

from infra.cloud import populated_backup as backup
from infra.cloud.durable_evidence import canonical

POSTGRES = 'postgres:18.4-alpine@sha256:9a8afca54e7861fd90fab5fdf4c42477a6b1cb7d293595148e674e0a3181de15'
DATABASE = 'goldtech_synthetic'
OWNER = 'goldtech_synthetic_owner'
RUNTIME = 'goldtech_runtime'
AUDIT_TABLES = (
    'Events', 'SecurityEvents', 'Diagnoses', 'DraftOrigins',
    'AssetHistory', 'AssetInspections', 'ComponentChanges', 'ProductServiceEvents',
)
REQUIRED_TABLES = (
    '__EFMigrationsHistory', 'AspNetUsers', 'AspNetRoles', 'AspNetUserRoles',
    'Tickets', 'Diagnoses', 'Events', 'SecurityEvents', 'DraftOrigins',
    'Sessions', 'Commands', 'InternalAssets', 'AssetComponents',
    'ComponentInstallations', 'AssetHistory', 'AssetInspections', 'ComponentChanges',
    'CustomerProducts', 'ProductServiceCases', 'RmaRecords', 'ProductServiceEvents',
)
REQUIRED_SEQUENCES = ('AssetServiceTags', 'product_service_number')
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
_OWNER_FLAGS = _RUNTIME_FLAGS | frozenset({'INHERIT', 'CREATEROLE', 'CREATEDB'})
_SAFE_ROLE_PARAMS = frozenset({'statement_timeout', 'idle_in_transaction_session_timeout', 'timezone', 'TimeZone'})


def _unquote_ident(token):
    return token[1:-1] if token.startswith('"') and token.endswith('"') else token


def _quote_ident(name):
    if not isinstance(name, str) or not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', name):
        raise ValueError('Invalid PostgreSQL identifier')
    return '"' + name + '"'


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


def _container_sql(container_id, query, *, user='postgres', database=DATABASE):
    return _docker_run(
        ['docker', 'exec', '-i', container_id, 'psql', '-XqAt', '-v', 'ON_ERROR_STOP=1',
         '-U', user, '-d', database],
        'Isolated PostgreSQL query',
        data=query.encode('utf-8'),
    ).decode('utf-8').strip()


def verify_roles_and_acls(exec_sql, *, require_login=True, require_connect=True):
    """Verify database/object ownership, least-privilege role flags, and table ACLs."""
    audit_values = ','.join(f"('{table}')" for table in AUDIT_TABLES)
    login_check = "AND r.rolcanlogin" if require_login else ""
    connect_check = f"AND has_database_privilege('{RUNTIME}', '{DATABASE}', 'CONNECT')" if require_connect else ""
    query = f"""
        SELECT json_build_object(
            'database_owner_ok', (
                SELECT pg_get_userbyid(datdba) = '{OWNER}' FROM pg_database WHERE datname = '{DATABASE}'
            ),
            'objects_owned_by_owner', NOT EXISTS (
                SELECT 1 FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname IN ('public', 'goldtech_operations')
                  AND c.relkind IN ('r', 'p', 'S')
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
                NOT pg_has_role('{RUNTIME}', '{OWNER}', 'MEMBER')
                AND (to_regrole('neon_superuser') IS NULL
                     OR NOT pg_has_role('{RUNTIME}', 'neon_superuser', 'MEMBER'))
            ),
            'public_schema_hardened', (
                NOT has_schema_privilege('public', 'public', 'CREATE')
                AND NOT has_schema_privilege('{RUNTIME}', 'public', 'CREATE')
                AND has_schema_privilege('{RUNTIME}', 'public', 'USAGE')
                AND NOT has_database_privilege('{RUNTIME}', '{DATABASE}', 'CREATE')
                {connect_check}
            ),
            'migrations_history_readonly', (
                has_table_privilege('{RUNTIME}', 'public."__EFMigrationsHistory"', 'SELECT')
                AND NOT has_table_privilege('{RUNTIME}', 'public."__EFMigrationsHistory"',
                                            'INSERT,UPDATE,DELETE,TRUNCATE')
            ),
            'audit_tables_append_only', NOT EXISTS (
                SELECT 1 FROM (VALUES {audit_values}) AS audit(name)
                WHERE NOT has_table_privilege('{RUNTIME}', format('public.%I', name), 'SELECT')
                   OR NOT has_table_privilege('{RUNTIME}', format('public.%I', name), 'INSERT')
                   OR has_table_privilege('{RUNTIME}', format('public.%I', name), 'UPDATE,DELETE,TRUNCATE')
            ),
            'operations_schema_hardened', (
                to_regnamespace('goldtech_operations') IS NULL
                OR (
                    NOT has_schema_privilege('{RUNTIME}', 'goldtech_operations', 'CREATE')
                    AND (
                        to_regclass('goldtech_operations.seed_target') IS NULL
                        OR (
                            has_table_privilege('{RUNTIME}', 'goldtech_operations.seed_target', 'SELECT')
                            AND NOT has_table_privilege('{RUNTIME}', 'goldtech_operations.seed_target',
                                                        'INSERT,UPDATE,DELETE,TRUNCATE')
                        )
                    )
                )
            )
        )::text;
    """
    raw = exec_sql(query)
    checks = json.loads(raw)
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
                   has_table_privilege('{RUNTIME}', c.oid, 'TRUNCATE') AS can_truncate
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
        ) x;
    """)
    return {'checks': checks, 'table_acls': json.loads(acl_raw)}


def capture_snapshot(exec_sql, *, projected_columns=None):
    """Capture full-row checksums, counts, sequences, constraints, and migration history."""
    table_meta = json.loads(exec_sql("""
        SELECT coalesce(json_agg(row_to_json(x) ORDER BY x.name), '[]'::json)::text
        FROM (
            SELECT c.relname AS name,
                   pg_get_userbyid(c.relowner) AS owner,
                   (SELECT json_agg(a.attname ORDER BY a.attnum)
                    FROM pg_attribute a
                    WHERE a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped) AS columns
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p')
        ) x;
    """))
    names = {item['name'] for item in table_meta}
    missing = sorted(set(REQUIRED_TABLES) - names)
    if missing:
        raise ValueError('Missing required application tables: ' + ', '.join(missing))
    tables = {}
    for item in table_meta:
        name = item['name']
        qname = _quote_ident(name)
        cols = item['columns'] or []
        if projected_columns is not None and name in projected_columns:
            wanted = projected_columns[name]
            if not set(wanted) <= set(cols):
                raise ValueError(f'Pre-existing column missing after migration on {name}')
            select_cols = ', '.join(_quote_ident(col) for col in wanted)
            source_sql = f'(SELECT {select_cols} FROM public.{qname})'
            used_cols = list(wanted)
        else:
            source_sql = f'public.{qname}'
            used_cols = list(cols)
        row_info = json.loads(exec_sql(f"""
            SELECT json_build_object(
                'row_count', count(*),
                'sha256', encode(sha256(coalesce(string_agg(h, E'\\n' ORDER BY h), '')::bytea), 'hex')
            )::text
            FROM (
                SELECT encode(sha256(row_to_json(t)::text::bytea), 'hex') AS h
                FROM {source_sql} t
            ) s;
        """))
        tables[name] = {
            'owner': item['owner'],
            'columns': used_cols,
            'row_count': row_info['row_count'],
            'sha256': row_info['sha256'],
        }
    seq_names = json.loads(exec_sql("""
        SELECT coalesce(json_agg(c.relname ORDER BY c.relname), '[]'::json)::text
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'S';
    """))
    missing_seqs = sorted(set(REQUIRED_SEQUENCES) - set(seq_names))
    if missing_seqs:
        raise ValueError('Missing required sequences: ' + ', '.join(missing_seqs))
    sequences = {}
    for seq in seq_names:
        info = json.loads(exec_sql(
            f'SELECT json_build_object(\'last_value\', last_value, \'is_called\', is_called)::text '
            f'FROM public.{_quote_ident(seq)};'
        ))
        sequences[seq] = info
    constraints = json.loads(exec_sql("""
        SELECT coalesce(json_agg(row_to_json(x) ORDER BY x.table_name, x.name), '[]'::json)::text
        FROM (
            SELECT c.conname AS name, r.relname AS table_name, c.contype AS kind,
                   pg_get_constraintdef(c.oid) AS definition
            FROM pg_constraint c
            JOIN pg_class r ON r.oid = c.conrelid
            JOIN pg_namespace n ON n.oid = r.relnamespace
            WHERE n.nspname = 'public'
        ) x;
    """))
    migrations = json.loads(exec_sql("""
        SELECT coalesce(json_agg("MigrationId" ORDER BY "MigrationId"), '[]'::json)::text
        FROM public."__EFMigrationsHistory";
    """))
    snapshot = {
        'tables': tables,
        'sequences': sequences,
        'constraints': constraints,
        'migrations': migrations,
    }
    snapshot['snapshot_sha256'] = hashlib.sha256(canonical(snapshot)).hexdigest()
    return snapshot


def compare_snapshots(source, restored, *, source_acls=None, restored_acls=None):
    """Require identical tables, full-row checksums, sequences, constraints, migrations, and ACLs."""
    for key in ('migrations', 'tables', 'sequences', 'constraints', 'snapshot_sha256'):
        if source.get(key) != restored.get(key):
            raise ValueError(f'Restored database {key} differs from source')
    if source_acls is not None and restored_acls is not None:
        left = source_acls['table_acls'] if isinstance(source_acls, dict) else source_acls
        right = restored_acls['table_acls'] if isinstance(restored_acls, dict) else restored_acls
        if left != right:
            raise ValueError('Restored database roles/ACLs differ from source')


def verify_preservation(before, exec_sql, expected_before, expected_after, *,
                        require_login=False, require_connect=False, allow_sequence_advance=False):
    """Prove incremental migration preserved all existing rows, identities, sequences, and ACLs."""
    if before.get('migrations') != expected_before:
        raise ValueError('Pre-migration history does not match approved baseline')
    projected = {name: info['columns'] for name, info in before['tables'].items()}
    after = capture_snapshot(exec_sql, projected_columns=projected)
    if after['migrations'] != expected_after:
        raise ValueError('Post-migration history does not match expected applied migrations')
    for name, prior in before['tables'].items():
        if name == '__EFMigrationsHistory':
            continue
        current = after['tables'].get(name)
        if not current or current['row_count'] != prior['row_count'] or current['sha256'] != prior['sha256']:
            raise ValueError(f'Post-migration data preservation check failed on {name}')
    for seq, prior in before['sequences'].items():
        current = after['sequences'].get(seq)
        if not current:
            raise ValueError(f'Sequence missing after migration: {seq}')
        if allow_sequence_advance:
            if current['last_value'] < prior['last_value']:
                raise ValueError(f'Sequence regressed after migration: {seq}')
        elif current != prior:
            raise ValueError(f'Sequence changed during maintenance migration: {seq}')
    after_constraints = {(c['table_name'], c['name'], c['kind']) for c in after['constraints']}
    for item in before['constraints']:
        if (item['table_name'], item['name'], item['kind']) not in after_constraints:
            raise ValueError(f'Pre-existing constraint dropped: {item["name"]}')
    acls = verify_roles_and_acls(exec_sql, require_login=require_login, require_connect=require_connect)
    return {'snapshot': after, 'acls': acls, 'preserved': True}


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
                              source_acls=expected_acls, restored_acls=acls['table_acls'])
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
