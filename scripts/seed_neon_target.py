"""Resolve and verify an explicitly approved synthetic Neon seed target."""
import json
import re
import subprocess

DATABASE = 'goldtech_synthetic'


def neon_get(path):
    result = subprocess.run(['neon', 'api', path, '--method', 'GET', '--output', 'json'],
                            check=True, capture_output=True, text=True, timeout=20)
    return json.loads(result.stdout)


def resolve(selected, approved, lookup=neon_get):
    if selected != approved or not re.fullmatch(
            r'[a-z0-9]+(?:-[a-z0-9]+)+/br-[a-z0-9]+(?:-[a-z0-9]+)*/goldtech_synthetic', selected):
        raise ValueError('Cloud seeding requires an explicitly approved project/branch/database')
    project_id, branch_id, database = selected.split('/')
    project_path = f'/projects/{project_id}'
    branch_path = f'{project_path}/branches/{branch_id}'
    project = lookup(project_path)['project']
    if project['id'] != project_id or project['pg_version'] != 18:
        raise ValueError('Provider project or PostgreSQL major version did not match')
    remote_db = lookup(f'{branch_path}/databases/{database}')['database']
    if remote_db['name'] != database or remote_db['branch_id'] != branch_id:
        raise ValueError('Provider branch or database did not match')
    endpoints = [item for item in lookup(f'{branch_path}/endpoints')['endpoints']
                 if item['type'] == 'read_write']
    if len(endpoints) != 1:
        raise ValueError('Expected one direct read/write endpoint for the approved branch')
    endpoint = endpoints[0]
    host = endpoint['host']
    if (endpoint['project_id'] != project_id or endpoint['branch_id'] != branch_id
            or not re.fullmatch(r'ep-[a-z0-9-]+(?:\.[a-z0-9-]+)+\.neon\.tech', host)
            or host.split('.')[0].endswith('-pooler')):
        raise ValueError('Provider endpoint does not match the approved branch')
    return host, f'goldtech-neon-synthetic-v1/{selected}'


def verify_database(read_sql, migration, runtime, marker, expected_migrations):
    identity_sql = """
        SELECT concat_ws('|', current_setting('server_version_num')::int / 10000,
          current_user, current_database(),
          (SELECT marker FROM goldtech_operations.seed_target WHERE singleton))
    """
    for connection in (migration, runtime):
        if read_sql(connection, identity_sql) != f"18|{connection['username']}|{DATABASE}|{marker}":
            raise ValueError('Connected database did not match the approved synthetic marker and role')
    applied = read_sql(migration, 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1')
    if not expected_migrations or applied.splitlines() != expected_migrations:
        raise ValueError('Database migration history does not match the reviewed source')
