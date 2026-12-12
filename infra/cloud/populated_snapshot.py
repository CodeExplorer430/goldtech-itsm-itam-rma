"""Snapshot, preservation, and seed-target verification for populated PostgreSQL 18 databases."""
import hashlib
import json
import re

from infra.cloud.durable_evidence import canonical

REQUIRED_TABLES = (
    '__EFMigrationsHistory', 'AspNetUsers', 'AspNetRoles', 'AspNetUserRoles',
    'Tickets', 'Diagnoses', 'Events', 'SecurityEvents', 'DraftOrigins',
    'Sessions', 'Commands', 'InternalAssets', 'AssetComponents',
    'ComponentInstallations', 'AssetHistory', 'AssetInspections', 'ComponentChanges',
    'CustomerProducts', 'ProductServiceCases', 'RmaRecords', 'ProductServiceEvents',
)
REQUIRED_SEQUENCES = ('AssetServiceTags', 'product_service_number')
CANARY_WRITABLE_TABLES = frozenset({'Tickets', 'Events', 'Diagnoses', 'Commands', 'Sessions', 'SecurityEvents'})
_UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')


def quote_ident(name):
    if not isinstance(name, str) or not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', name):
        raise ValueError('Invalid PostgreSQL identifier')
    return '"' + name + '"'


def read_seed_target_marker(exec_sql):
    raw = exec_sql("""
        SELECT CASE
            WHEN to_regclass('goldtech_operations.seed_target') IS NULL THEN NULL
            ELSE (SELECT marker FROM goldtech_operations.seed_target WHERE singleton)
        END;
    """)
    return raw or None


def verify_seed_target_marker(exec_sql, expected_marker, *, required=False):
    actual = read_seed_target_marker(exec_sql)
    if actual is None:
        if required:
            raise ValueError('Missing goldtech_operations.seed_target marker')
        return None
    if actual != expected_marker:
        raise ValueError('Database seed_target marker does not match approved Neon target')
    return actual


def _table_hash(exec_sql, source_sql):
    return json.loads(exec_sql(f"""
        SELECT json_build_object(
            'row_count', count(*),
            'sha256', encode(sha256(coalesce(string_agg(h, E'\\n' ORDER BY h), '')::bytea), 'hex')
        )::text
        FROM (
            SELECT encode(sha256(row_to_json(t)::text::bytea), 'hex') AS h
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


def capture_snapshot(exec_sql, *, projected_columns=None, canary_ticket_ids=None):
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
    names = {item['name'] for item in table_meta}
    missing = sorted(set(REQUIRED_TABLES) - names)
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
    migrations = json.loads(exec_sql("""
        SELECT coalesce(json_agg("MigrationId" ORDER BY "MigrationId"), '[]'::json)::text
        FROM public."__EFMigrationsHistory";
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
    acls = verify_acls_fn(exec_sql, require_login=require_login, require_connect=require_connect)
    return {'snapshot': after, 'acls': acls, 'preserved': True}


def verify_canary_preservation(before_canary, exec_sql, expected_after, canary_ticket_ids, *,
                               verify_acls_fn, require_login=True, require_connect=True):
    """Prove scoped canary writes touched ONLY designated canary tickets and append-only logs."""
    projected = {name: info['columns'] for name, info in before_canary['tables'].items()}
    after = capture_snapshot(exec_sql, projected_columns=projected, canary_ticket_ids=canary_ticket_ids)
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
        elif name in ('Events', 'Diagnoses', 'SecurityEvents'):
            if current['row_count'] < prior['row_count']:
                raise ValueError(f'Append-only table lost rows during canary: {name}')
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
