"""Snapshot, preservation, and seed-target verification for populated PostgreSQL 18 databases."""
import hashlib
import json
import re

from infra.cloud.durable_evidence import canonical

ACCOUNT_ADMIN_MIGRATION = '20261214000000_AccountAdministrationAndRecovery'
REQUIRED_TABLES = (
    '__EFMigrationsHistory', 'AspNetUsers', 'AspNetRoles', 'AspNetUserRoles',
    'AccountCredentials',
    'Tickets', 'Diagnoses', 'Events', 'SecurityEvents', 'DraftOrigins',
    'Sessions', 'Commands', 'InternalAssets', 'AssetComponents',
    'ComponentInstallations', 'AssetHistory', 'AssetInspections', 'ComponentChanges',
    'CustomerProducts', 'ProductServiceCases', 'RmaRecords', 'ProductServiceEvents',
)
PRE_ACCOUNT_ADMIN_TABLES = tuple(t for t in REQUIRED_TABLES if t != 'AccountCredentials')
REQUIRED_SEQUENCES = ('AssetServiceTags', 'product_service_number')
CANARY_WRITABLE_TABLES = frozenset({'Tickets', 'Events', 'Diagnoses', 'Commands'})
# Authoritative privilege matrix from docs/security/staging-runtime-grants.md & StagingRuntimeGrants.cs
# (table_name, select, insert, update, delete) — TRUNCATE, REFERENCES, TRIGGER always forbidden.
RUNTIME_PRIVILEGE_MATRIX = (
    ('__EFMigrationsHistory', True, False, False, False),
    ('AspNetRoles', True, False, False, False),
    ('AspNetUserRoles', True, True, False, True),
    ('AspNetUsers', True, True, True, False),
    ('AccountCredentials', True, True, True, True),
    ('Sessions', True, True, True, True),
    ('Commands', True, True, False, True),
    ('Tickets', True, True, True, False),
    ('InternalAssets', True, True, True, False),
    ('ComponentInstallations', True, True, True, False),
    ('ProductServiceCases', True, True, True, False),
    ('RmaRecords', True, True, True, False),
    ('Events', True, True, False, False),
    ('SecurityEvents', True, True, False, False),
    ('Diagnoses', True, True, False, False),
    ('DraftOrigins', True, True, False, False),
    ('AssetHistory', True, True, False, False),
    ('AssetInspections', True, True, False, False),
    ('ComponentChanges', True, True, False, False),
    ('ProductServiceEvents', True, True, False, False),
    ('AssetComponents', True, True, False, False),
    ('CustomerProducts', True, True, False, False),
)
_PRE_ACCOUNT_ADMIN_OVERRIDES = {
    'AspNetUserRoles': (True, False, False, False),
    'AspNetUsers': (True, False, True, False),
    'Sessions': (True, True, False, True),
}
PRE_ACCOUNT_ADMIN_PRIVILEGE_MATRIX = tuple(
    (name, *_PRE_ACCOUNT_ADMIN_OVERRIDES[name]) if name in _PRE_ACCOUNT_ADMIN_OVERRIDES
    else (name, sel, ins, upd, del_)
    for name, sel, ins, upd, del_ in RUNTIME_PRIVILEGE_MATRIX
    if name != 'AccountCredentials'
)
_UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
_MARKER_RE = re.compile(r'^goldtech-neon-synthetic-v1/[a-z0-9-]+/br-[a-z0-9-]+/goldtech_synthetic$')


def quote_ident(name):
    if not isinstance(name, str) or not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', name):
        raise ValueError('Invalid PostgreSQL identifier')
    return '"' + name + '"'


def read_seed_target_marker(exec_sql):
    raw = exec_sql("""
        SELECT CASE
            WHEN to_regclass('goldtech_operations.seed_target') IS NULL THEN NULL
            ELSE (xpath('/table/row/marker/text()', query_to_xml(
                'SELECT marker FROM goldtech_operations.seed_target WHERE singleton', false, false, ''
            )))[1]::text
        END;
    """)
    if not isinstance(raw, str):
        return None
    stripped = raw.strip()
    return stripped or None


def verify_seed_target_marker(exec_sql, expected_marker, *, required=True):
    if not isinstance(expected_marker, str) or not _MARKER_RE.fullmatch(expected_marker):
        raise ValueError('Invalid expected goldtech_operations.seed_target marker')
    actual = read_seed_target_marker(exec_sql)
    if actual is None:
        if required:
            raise ValueError('Missing goldtech_operations.seed_target marker')
        return None
    if not _MARKER_RE.fullmatch(actual) or actual != expected_marker:
        raise ValueError('Database seed_target marker does not match approved Neon target')
    return actual


def _table_hash(exec_sql, source_sql):
    return json.loads(exec_sql(f"""
        SELECT json_build_object(
            'row_count', count(*),
            'sha256', encode(sha256(convert_to(coalesce(string_agg(h, E'\\n' ORDER BY h), ''), 'UTF8')), 'hex')
        )::text
        FROM (
            SELECT encode(sha256(convert_to(row_to_json(t)::text, 'UTF8')), 'hex') AS h
            FROM {source_sql} t
        ) s;
    """))


def _non_canary_checksums(exec_sql, tables_cols, canary_ticket_ids):
    for tid in canary_ticket_ids:
        if not isinstance(tid, str) or not _UUID_RE.fullmatch(tid):
            raise ValueError('Invalid canary ticket UUID')
    id_list = ', '.join(f"'{tid}'::uuid" for tid in canary_ticket_ids)
    result = {}
    for table, col in (('Tickets', 'Id'), ('Events', 'TicketId'), ('Diagnoses', 'TicketId')):
        cols = ', '.join(quote_ident(c) for c in tables_cols[table])
        source_sql = f'(SELECT {cols} FROM public.{quote_ident(table)} WHERE {quote_ident(col)} NOT IN ({id_list}))'
        result[table] = _table_hash(exec_sql, source_sql)
    return result


def _capture_commands_state(exec_sql, cols, *, reference_at=None):
    """Capture per-row digests and expiry status for public.Commands relative to snapshot time."""
    if not cols or 'Id' not in cols:
        return None
    select_cols = ', '.join(f'c.{quote_ident(col)}' for col in cols)
    has_expiry = 'ExpiresAt' in cols
    if reference_at is None:
        ts_raw = exec_sql("""
            SELECT to_char(NOW() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"');
        """)
        captured_at = ts_raw.strip() if isinstance(ts_raw, str) and ts_raw.strip().endswith('Z') else None
    else:
        captured_at = reference_at
    if has_expiry and captured_at:
        if not re.fullmatch(r'[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?Z', captured_at):
            raise ValueError('Invalid snapshot timestamp for Commands preservation')
        unexpired_expr = f'c."ExpiresAt" > \'{captured_at}\'::timestamptz'
    elif has_expiry:
        unexpired_expr = 'c."ExpiresAt" > NOW()'
    else:
        unexpired_expr = 'true'
    actor_col = 'lower(u."UserName")' if 'ActorId' in cols else 'NULL::text'
    actor_join = 'LEFT JOIN public."AspNetUsers" u ON u."Id" = c."ActorId"' if 'ActorId' in cols else ''
    op_expr = 'c."Operation"' if 'Operation' in cols else 'NULL::text'
    raw = exec_sql(f"""
        SELECT coalesce(json_agg(row_to_json(x) ORDER BY x.id), '[]'::json)::text
        FROM (
            SELECT c."Id"::text AS id,
                   encode(sha256(convert_to(row_to_json((SELECT r FROM (SELECT {select_cols}) r))::text, 'UTF8')), 'hex') AS sha256,
                   ({unexpired_expr}) AS unexpired,
                   {op_expr} AS operation,
                   {actor_col} AS actor
            FROM public."Commands" c
            {actor_join}
        ) x;
    """)
    rows = json.loads(raw)
    if not isinstance(rows, list):
        return None
    by_id = {}
    unexpired_ids = []
    for item in rows:
        if not isinstance(item, dict) or 'id' not in item or 'sha256' not in item:
            return None
        row_id = str(item['id'])
        by_id[row_id] = {
            'sha256': item['sha256'],
            'unexpired': bool(item.get('unexpired', True)),
            'operation': item.get('operation'),
            'actor': item.get('actor'),
        }
        if item.get('unexpired', True):
            unexpired_ids.append(row_id)
    return {
        'captured_at': captured_at,
        'rows': by_id,
        'unexpired_ids': sorted(unexpired_ids),
    }


def _verify_commands_preservation(before_cmd, after_cmd, canary_ticket_ids, *,
                                  canary_accounts=None, allowed_canary_operations=None):
    if before_cmd is None or after_cmd is None:
        return
    before_rows = before_cmd.get('rows') or {}
    after_rows = after_cmd.get('rows') or {}
    unexpired_before = set(before_cmd.get('unexpired_ids') or ())
    # 1. Every pre-existing unexpired Commands row must survive unmodified.
    for row_id in unexpired_before:
        if row_id not in after_rows:
            raise ValueError('Pre-existing unexpired Commands row deleted during canary')
        if after_rows[row_id]['sha256'] != before_rows[row_id]['sha256']:
            raise ValueError('Pre-existing unexpired Commands row mutated during canary')
    # 2. Pre-existing expired rows may be deleted (expiration cleanup) but never mutated in place.
    for row_id, prior in before_rows.items():
        if row_id not in unexpired_before and row_id in after_rows:
            if after_rows[row_id]['sha256'] != prior['sha256']:
                raise ValueError('Pre-existing Commands row mutated during canary')
    # 3. Newly inserted Commands rows must match designated canary tickets/operations and actor scope.
    allowed_ops = set(allowed_canary_operations) if allowed_canary_operations is not None else {
        'record_work_log', 'verify_diagnosis',
    }
    expected_cmd_ops = set()
    for tid in canary_ticket_ids:
        if 'record_work_log' in allowed_ops:
            expected_cmd_ops.add(f'{tid}/worklogs')
        if 'verify_diagnosis' in allowed_ops:
            expected_cmd_ops.add(f'{tid}/diagnosis')
    allowed_actors = {a.casefold() for a in canary_accounts} if canary_accounts else None
    for row_id, info in after_rows.items():
        if row_id in before_rows:
            continue
        if info.get('operation') not in expected_cmd_ops:
            raise ValueError('Unexpected non-canary Commands row inserted during canary')
        if allowed_actors is not None:
            actor = info.get('actor')
            if not isinstance(actor, str) or actor.casefold() not in allowed_actors:
                raise ValueError('Commands row inserted by non-canary actor during canary')


def capture_snapshot(exec_sql, *, projected_columns=None, canary_ticket_ids=None,
                     commands_reference_at=None):
    """Capture full-row checksums, counts, sequences, constraints, seed marker, and migrations."""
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
    migrations = json.loads(exec_sql("""
        SELECT coalesce(json_agg("MigrationId" ORDER BY "MigrationId"), '[]'::json)::text
        FROM public."__EFMigrationsHistory";
    """))
    required_tables = REQUIRED_TABLES if ACCOUNT_ADMIN_MIGRATION in migrations else PRE_ACCOUNT_ADMIN_TABLES
    names = {item['name'] for item in table_meta}
    missing = sorted(set(required_tables) - names)
    if missing:
        raise ValueError('Missing required application tables: ' + ', '.join(missing))
    tables = {}
    for item in table_meta:
        name = item['name']
        qname = quote_ident(name)
        cols = item['columns'] or []
        if projected_columns is not None and name in projected_columns:
            wanted = projected_columns[name]
            if not set(wanted) <= set(cols):
                raise ValueError(f'Pre-existing column missing after migration on {name}')
            select_cols = ', '.join(quote_ident(col) for col in wanted)
            source_sql = f'(SELECT {select_cols} FROM public.{qname})'
            used_cols = list(wanted)
        else:
            source_sql = f'public.{qname}'
            used_cols = list(cols)
        row_info = _table_hash(exec_sql, source_sql)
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
        sequences[seq] = json.loads(exec_sql(
            f'SELECT json_build_object(\'last_value\', last_value, \'is_called\', is_called)::text '
            f'FROM public.{quote_ident(seq)};'
        ))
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
    snapshot = {
        'tables': tables,
        'sequences': sequences,
        'constraints': constraints,
        'migrations': migrations,
        'seed_target_marker': read_seed_target_marker(exec_sql),
    }
    if canary_ticket_ids:
        snapshot['non_canary_checksums'] = _non_canary_checksums(
            exec_sql, {k: v['columns'] for k, v in tables.items()}, canary_ticket_ids,
        )
        cmd_state = _capture_commands_state(
            exec_sql, tables['Commands']['columns'], reference_at=commands_reference_at,
        )
        if cmd_state is not None:
            snapshot['commands_state'] = cmd_state
    snapshot['snapshot_sha256'] = hashlib.sha256(canonical(snapshot)).hexdigest()
    return snapshot


def compare_snapshots(source, restored, *, source_acls=None, restored_acls=None):
    """Require identical tables, full-row checksums, sequences, constraints, marker, and ACLs."""
    for key in ('migrations', 'tables', 'sequences', 'constraints', 'seed_target_marker', 'snapshot_sha256'):
        if source.get(key) != restored.get(key):
            raise ValueError(f'Restored database {key} differs from source')
    if source_acls is not None and restored_acls is not None:
        left = source_acls['table_acls'] if isinstance(source_acls, dict) else source_acls
        right = restored_acls['table_acls'] if isinstance(restored_acls, dict) else restored_acls
        if left != right:
            raise ValueError('Restored database roles/ACLs differ from source')


def verify_preservation(before, exec_sql, expected_before, expected_after, *,
                        verify_acls_fn, require_login=False, require_connect=False,
                        allow_sequence_advance=False):
    """Prove incremental migration preserved all existing rows, identities, sequences, and ACLs."""
    if before.get('migrations') != expected_before:
        raise ValueError('Pre-migration history does not match approved baseline')
    projected = {name: info['columns'] for name, info in before['tables'].items()}
    after = capture_snapshot(exec_sql, projected_columns=projected)
    if after['migrations'] != expected_after:
        raise ValueError('Post-migration history does not match expected applied migrations')
    if after.get('seed_target_marker') != before.get('seed_target_marker'):
        raise ValueError('seed_target marker changed during migration')
    account_admin_applied = (
        ACCOUNT_ADMIN_MIGRATION in expected_after
        and ACCOUNT_ADMIN_MIGRATION not in expected_before
    )
    if account_admin_applied and 'AccountCredentials' not in after['tables']:
        raise ValueError('Post-migration table missing: AccountCredentials')
    for name, prior in before['tables'].items():
        if name == '__EFMigrationsHistory':
            continue
        current = after['tables'].get(name)
        if account_admin_applied and name == 'AspNetRoles':
            if not current or current['row_count'] != prior['row_count'] + 1:
                raise ValueError('Post-migration data preservation check failed on AspNetRoles')
            select_cols = ', '.join(quote_ident(col) for col in prior['columns'])
            existing_roles = _table_hash(
                exec_sql,
                f'(SELECT {select_cols} FROM public."AspNetRoles" WHERE "NormalizedName" IS DISTINCT FROM \'ACCOUNTADMIN\')',
            )
            added_admin_roles = int(exec_sql(
                'SELECT count(*) FROM public."AspNetRoles" '
                "WHERE \"Name\" = 'AccountAdmin' AND \"NormalizedName\" = 'ACCOUNTADMIN';"
            ))
            if (existing_roles['row_count'] != prior['row_count']
                    or existing_roles['sha256'] != prior['sha256']
                    or added_admin_roles != 1):
                raise ValueError('Post-migration data preservation check failed on AspNetRoles')
            continue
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
    acls = verify_acls_fn(exec_sql, require_login=require_login, require_connect=require_connect)
    return {'snapshot': after, 'acls': acls, 'preserved': True}


def verify_canary_preservation(before_canary, exec_sql, expected_after, canary_ticket_ids, *,
                               verify_acls_fn, require_login=True, require_connect=True,
                               canary_accounts=None, allowed_canary_operations=None):
    """Prove scoped canary writes touched ONLY designated canary tickets, audit logs, and canary commands."""
    projected = {name: info['columns'] for name, info in before_canary['tables'].items()}
    before_cmd = before_canary.get('commands_state')
    ref_at = before_cmd.get('captured_at') if isinstance(before_cmd, dict) else None
    after = capture_snapshot(
        exec_sql, projected_columns=projected, canary_ticket_ids=canary_ticket_ids,
        commands_reference_at=ref_at,
    )
    if after['migrations'] != expected_after:
        raise ValueError('Post-canary migration history mismatch')
    if after.get('seed_target_marker') != before_canary.get('seed_target_marker'):
        raise ValueError('seed_target marker changed during canary')
    for name, prior in before_canary['tables'].items():
        if name == '__EFMigrationsHistory':
            continue
        current = after['tables'].get(name)
        if not current:
            raise ValueError(f'Table missing after canary: {name}')
        if name not in CANARY_WRITABLE_TABLES:
            if current['row_count'] != prior['row_count'] or current['sha256'] != prior['sha256']:
                raise ValueError(f'Non-canary table mutated during scoped canary: {name}')
        elif name == 'Tickets':
            if current['row_count'] != prior['row_count']:
                raise ValueError('Canary unexpectedly created or deleted Tickets rows')
        elif name in ('Events', 'Diagnoses'):
            if current['row_count'] < prior['row_count']:
                raise ValueError(f'Append-only table lost rows during canary: {name}')
        elif name == 'Commands':
            if before_cmd is not None:
                _verify_commands_preservation(
                    before_cmd, after.get('commands_state'), canary_ticket_ids,
                    canary_accounts=canary_accounts,
                    allowed_canary_operations=allowed_canary_operations,
                )
            elif current['row_count'] != prior['row_count'] or current['sha256'] != prior['sha256']:
                raise ValueError('Commands table mutated without pre-canary command state baseline')
    if before_canary.get('non_canary_checksums') != after.get('non_canary_checksums'):
        raise ValueError('Non-canary ticket or audit rows mutated during scoped canary')
    for seq, prior in before_canary['sequences'].items():
        current = after['sequences'].get(seq)
        if not current or current['last_value'] < prior['last_value']:
            raise ValueError(f'Sequence regressed during canary: {seq}')
    after_constraints = {(c['table_name'], c['name'], c['kind']) for c in after['constraints']}
    for item in before_canary['constraints']:
        if (item['table_name'], item['name'], item['kind']) not in after_constraints:
            raise ValueError(f'Constraint dropped during canary: {item["name"]}')
    acls = verify_acls_fn(exec_sql, require_login=require_login, require_connect=require_connect)
    return {'snapshot': after, 'acls': acls, 'preserved': True}
