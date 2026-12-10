"""Database steps for the approved local release, shared with the Neon rehearsal primitives."""
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import importlib.util
import json
import re
from pathlib import Path
import secrets
import selectors
import subprocess
import tempfile
from types import SimpleNamespace

from infra.cloud.durable_evidence import canonical, private_file
from infra.cloud.migration_artifact import validate_migrations
from infra.cloud.operator_preflight import TARGET
from scripts.seed_neon_target import neon_get, resolve

SPEC = importlib.util.spec_from_file_location('neon_rehearsal', Path(__file__).with_name('neon-operations.py'))
ops = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ops)
TOTALS = dict(employees=36, assets=85, tickets=120, rma_cases=24)
TABLES = dict(employees='AspNetUsers', assets='InternalAssets', tickets='Tickets', rma_cases='ProductServiceCases')


def connect(target):
    host, marker = resolve(target, target)
    project, branch, database = target.split('/')
    metadata = neon_get(f'/projects/{project}/branches/{branch}/databases/{database}')['database']
    ops.require(metadata.get('owner_name') == ops.OWNER, 'Unexpected provider database owner')
    owner = ops.credentials(branch, host, ops.OWNER)
    identity = ops.sql(owner, """SELECT concat_ws('|', current_user, current_database(),
        current_setting('server_version_num')::int / 10000, current_setting('transaction_read_only'))""")
    ops.require(identity == f'{ops.OWNER}|{database}|18|off', 'Unexpected SQL migration identity')
    return owner, marker


def qa_target(branch):
    project, durable, database = TARGET.split('/')
    if branch is None:
        raise ValueError('An expiring Neon QA child is required')
    if not re.fullmatch(r'br-[a-z0-9-]+', branch):
        raise ValueError('Invalid QA branch')
    entry = neon_get(f'/projects/{project}/branches/{branch}')['branch']
    ops.require(entry.get('id') == branch and entry.get('parent_id') == durable
                and entry.get('name', '').startswith('goldtech-release-qa-')
                and entry.get('default') is False and entry.get('current_state') == 'ready'
                and datetime.fromisoformat(entry['expires_at']) > datetime.now(timezone.utc),
                'Expected an expiring QA child of the approved staging branch')
    return f'{project}/{branch}/{database}'


def local_password(path):
    try:
        with path.open('x') as file:
            file.write(secrets.token_hex(32))
    except FileExistsError:
        pass
    with private_file(path) as file:
        value = file.read().decode()
    if len(value) != 64 or any(c not in '0123456789abcdef' for c in value):
        raise ValueError('Invalid local credential file')
    return value


def connection_string(config, tls=True):
    pairs = dict(Host=config['PGHOST'], Port=config['PGPORT'], Database=config['PGDATABASE'],
                 Username=config['PGUSER'], Password=config['PGPASSWORD'])
    ops.require(all(not set(value) & set(';\r\n\'"') for value in pairs.values()),
                'Unsupported seed connection value')
    connection = ';'.join(f'{key}={value}' for key, value in pairs.items())
    if tls:
        connection += ';SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable;Include Error Detail=false'
    return connection


def runtime_config(owner, password):
    return owner | {'PGUSER': ops.RUNTIME, 'PGPASSWORD': password}


def initialize(owner, runtime, marker):
    # Called only after a verified backup and an empty target, or on an empty disposable QA branch.
    password = runtime['PGPASSWORD']
    ops.require(len(password) == 64 and set(password) <= set('0123456789abcdef'),
                'Invalid generated runtime credential')
    ops.require(re.fullmatch(r'goldtech-neon-synthetic-v1/[a-z0-9-]+/br-[a-z0-9-]+/goldtech_synthetic', marker),
                'Invalid marker')
    ops.sql(owner, f"""
        BEGIN;
        CREATE ROLE {ops.RUNTIME} LOGIN PASSWORD '{password}' NOINHERIT
            NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
        REVOKE CREATE ON SCHEMA public FROM PUBLIC;
        GRANT CONNECT ON DATABASE {ops.DATABASE} TO {ops.RUNTIME};
        GRANT USAGE ON SCHEMA public TO {ops.RUNTIME};
        CREATE SCHEMA goldtech_operations;
        REVOKE ALL ON SCHEMA goldtech_operations FROM PUBLIC;
        CREATE TABLE goldtech_operations.seed_target (
            singleton boolean PRIMARY KEY CHECK (singleton), marker text NOT NULL
        );
        INSERT INTO goldtech_operations.seed_target VALUES (true, '{marker}');
        GRANT USAGE ON SCHEMA goldtech_operations TO {ops.RUNTIME};
        GRANT SELECT ON goldtech_operations.seed_target TO {ops.RUNTIME};
        COMMIT;
    """, 'Initialize distinct Goldtech runtime identity')


def assert_empty(owner):
    ops.require(ops.sql(owner, """
        SELECT to_regnamespace('goldtech_operations') IS NULL
           AND NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                           WHERE n.nspname='public')
           AND NOT EXISTS (SELECT FROM pg_namespace WHERE nspname NOT IN ('public','information_schema')
                           AND nspname !~ '^pg_')
           AND to_regrole('goldtech_runtime') IS NULL
    """) == 't', 'Expected an empty, unclaimed synthetic database')
    ops.require_empty_database(owner)


def assert_marker(runtime, marker):
    actual = ops.sql(runtime, 'SELECT marker FROM goldtech_operations.seed_target WHERE singleton;')
    ops.require(actual == marker, 'Connected runtime marker does not match the provider target')


def assert_runtime(runtime, marker):
    assert_marker(runtime, marker)
    ops.runtime_assertions(runtime)
    ops.require(ops.sql(runtime, """
        SELECT NOT has_table_privilege('public."__EFMigrationsHistory"','INSERT,UPDATE,DELETE,TRUNCATE')
           AND NOT pg_has_role(current_user, 'goldtech_synthetic_owner', 'MEMBER')
    """) == 't', 'Runtime can modify migration history or assume the migration owner')
    ids = ops.sql(runtime, ops.HISTORY + ';').splitlines()
    validate_migrations(ids)
    return ids


def inventory(owner):
    inventories = {}
    for field, table in TABLES.items():
        records = ops.sql(owner, f'SELECT "Id" FROM public."{table}" ORDER BY "Id";').splitlines()
        ops.require(len(records) == TOTALS[field], 'Unexpected durable seed inventory')
        inventories[field] = dict(count=len(records), sha256=hashlib.sha256(canonical(records)).hexdigest())
    return inventories


def seed_twice(image, target, owner, runtime, credentials):
    with tempfile.TemporaryDirectory(prefix='goldtech-seed-image-') as temp:
        cid = ops.run(['docker', 'create', image], 'Open pinned seed image').decode().strip()
        try:
            ops.run(['docker', 'cp', f'{cid}:/app/.', temp], 'Extract pinned seed binaries')
        finally:
            ops.run(['docker', 'rm', '-v', cid], 'Remove temporary seed container')
        env = ops.pg_env({}) | {
            'ConnectionStrings__Database': connection_string(owner, tls=False),
            'STAGING_RUNTIME_CONNECTION': connection_string(runtime, tls=False),
            'GOLDTECH_NEON_APPROVED_SEED_TARGET': target,
        }
        runs = []
        for _ in range(2):
            result = subprocess.run(
                ['python3', str(ops.ROOT / 'scripts/seed-synthetic-staging.py'), '--neon', '--confirm-target', target,
                 '--credentials', str(credentials), '--api-dll', str(Path(temp) / 'Goldtech.Api.dll')],
                check=True, capture_output=True, env=env, timeout=1200)
            ops.require(json.loads(result.stdout) == TOTALS, 'Seed reports unexpected counts')
            runs.append(inventory(owner))
        ops.require(runs[0] == runs[1], 'Seed changed record IDs on retry')
        return runs


def migrate(image, owner):
    ops.migrate(SimpleNamespace(image=image), owner)


@contextmanager
def lock(owner):
    # Session lock spans backup, EF, seed and deploy despite their separate SQL connections.
    with subprocess.Popen(['psql', '-XqwAt', '-v', 'ON_ERROR_STOP=1'],
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          text=True, env=ops.pg_env(owner)) as session:
        try:
            session.stdin.write('SELECT pg_try_advisory_lock(429030432624171311);\n')
            session.stdin.flush()
            with selectors.DefaultSelector() as selector:
                selector.register(session.stdout, selectors.EVENT_READ)
                if not selector.select(timeout=30) or session.stdout.readline().strip() != 't':
                    raise ValueError('Another durable operation is active or the database lock is unavailable')
            yield
        finally:
            session.terminate()
            try:
                session.wait(timeout=10)
            except subprocess.TimeoutExpired:
                session.kill()
