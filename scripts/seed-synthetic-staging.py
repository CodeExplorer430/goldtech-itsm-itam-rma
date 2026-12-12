"""Populate a dedicated synthetic staging database through a loopback Goldtech API."""
import argparse
import fcntl
import http.client
import json
import os
from pathlib import Path
import re
import secrets
import socket
import ssl
import stat
import subprocess
import sys
import tempfile
import time
import urllib.parse


ROOT = Path(__file__).resolve().parent.parent
DLL = ROOT / 'src/Goldtech.Api/bin/Release/net10.0/Goldtech.Api.dll'
TEAMS = ('sales', 'receiving', 'finance', 'dispatch', 'support', 'admin')
PEOPLE = [(f'{team}-{i:02}@goldtech.example', 'Requester') for team in TEAMS for i in range(1, 6)]
PEOPLE += [(f'{name}@goldtech.example', role) for name, role in (
    ('tech-01', 'Technician'), ('tech-02', 'Technician'), ('tech-03', 'Technician'),
    ('supervisor', 'Supervisor'), ('asset-admin', 'AssetAdmin'), ('service-desk', 'ServiceStaff'))]
TOTALS = dict(employees=36, assets=85, tickets=120, rma_cases=24)
PREFIX = 'GT-DEMO-V1-'
TICKETS = '/tickets'
ASSETS = '/assets'
RMA = '/product-service-cases'


def validate_target(connection, confirmation, *, neon_host=None):
    pairs = {}
    for part in connection.split(';'):
        if not part:
            continue
        key, _, value = part.partition('=')
        key = key.strip().lower()
        if key in pairs or key not in ('host', 'port', 'database', 'username', 'password') or not value or any(
                char in value for char in '\r\n"\''):
            raise ValueError('Expected an explicit staging connection with unique unquoted fields')
        pairs[key] = value
    if (set(pairs) != {'host', 'port', 'database', 'username', 'password'}
            or pairs['host'] != (neon_host or '127.0.0.1') or pairs['database'] != 'goldtech_synthetic'
            or not re.fullmatch(r'[1-9][0-9]{0,4}', pairs['port'])
            or int(pairs['port']) > 65535
            or (neon_host and pairs['port'] != '5432')
            or confirmation != f"{pairs['host']}:{pairs['port']}/{pairs['database']}"):
        raise ValueError('Connection does not match the verified synthetic staging endpoint')
    return pairs


def validate_cluster_identity(name, marker, actual_system_id, expected_system_id):
    if (name != 'goldtech-synthetic-staging' or marker != 'goldtech-synthetic-staging-v1'
            or not re.fullmatch(r'[1-9][0-9]{9,19}', expected_system_id)
            or actual_system_id != expected_system_id):
        raise ValueError('Only the explicitly named local synthetic staging cluster is accepted')


def validate_seed_inventory(labels, expected):
    labels = [label for label in labels if label.startswith(PREFIX)]
    if len(labels) != len(set(labels)) or not set(labels) <= expected:
        raise ValueError('Unexpected or duplicate demo labels; inspect staging before any domain writes')


def validate_account_names(actual, expected, require_all=False):
    if not actual <= expected or (require_all and actual != expected):
        raise ValueError('Unexpected reserved-domain demo accounts; inspect staging before domain writes')


def preflight_seed_inventory(target, *, synthetic_only=False):
    expected_assets = {f'{PREFIX}A{i:03} ' + ('Receiving desktop', 'Barcode scanner', 'Dispatch label printer',
                                             'Inventory laptop', 'Sales monitor')[i % 5]
                       for i in range(1, TOTALS['assets'] + 1)}
    expected_tickets = {f'{PREFIX}T{i:03} {ISSUES[i % len(ISSUES)][0]}'
                        for i in range(1, TOTALS['tickets'] + 1)}
    expected_rma = {f'{PREFIX}R{i:03}' for i in range(1, TOTALS['rma_cases'] + 1)}
    for relation, label, expected in (
        ('"InternalAssets"', '"Description"', expected_assets),
        ('"Tickets"', '"Title"', expected_tickets),
        ('"CustomerProducts" p', 'p."CustomerReference"', expected_rma),
    ):
        query = f"SELECT {label} FROM {relation}"
        if label == 'p."CustomerReference"':
            join = 'LEFT JOIN' if synthetic_only else 'JOIN'
            query += f' {join} "ProductServiceCases" c ON c."ProductId"=p."Id"'
        if not synthetic_only:
            query += f" WHERE left({label}, length('{PREFIX}')) = '{PREFIX}'"
        labels = (json.loads(read_sql(target, f"SELECT coalesce(json_agg(label), '[]') "
                                              f"FROM ({query}) AS labels(label)"))
                  if synthetic_only else read_sql(target, query).splitlines())
        if synthetic_only and not set(labels) <= expected:
            raise ValueError('Cloud seed target contains unrelated business records')
        validate_seed_inventory(labels, expected)


def read_sql(target, query):
    env = {key: value for key, value in os.environ.items() if not key.startswith('PG')}
    env['PGPASSWORD'] = target['password']
    env['PGOPTIONS'] = '-c default_transaction_read_only=on'
    if target['host'] != '127.0.0.1':
        env.update(PGSSLMODE='verify-full', PGSSLROOTCERT='system', PGCHANNELBINDING='require',
                   PGGSSENCMODE='disable')
    result = subprocess.run(
        ['psql', '-XwAt', '-v', 'ON_ERROR_STOP=1', '-h', target['host'], '-p', target['port'],
         '-U', target['username'], '-d', target['database'], '-c', query],
        env=env, capture_output=True, check=True, text=True, timeout=15)
    return result.stdout.strip()


def open_credentials(path):
    parent = path.parent.resolve()
    if (parent == ROOT or ROOT in parent.parents or not parent.is_dir()
            or parent.stat().st_uid != os.getuid() or parent.stat().st_mode & 0o077):
        raise ValueError('Credentials require an owner-only directory outside the repository')
    fd = os.open(path, os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW | os.O_NONBLOCK, 0o600)
    file = os.fdopen(fd, 'r+', encoding='utf-8')
    try:
        details = os.fstat(fd)
        if (not stat.S_ISREG(details.st_mode) or details.st_mode & 0o077
                or details.st_uid != os.getuid() or details.st_nlink != 1):
            raise ValueError('Expected an owner-only regular credential file')
        fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        return file
    except BaseException:
        file.close()
        raise


def credentials(file, target):
    text = file.read()
    if text:
        saved = json.loads(text)
        accounts = saved['accounts']
        if saved['target'] != target or set(accounts) != {name for name, _ in PEOPLE} or not all(
                isinstance(value, str) and len(value) >= 24 for value in accounts.values()):
            raise ValueError('Credential file does not match this target and seed version')
        return accounts
    accounts = {name: 'Demo!' + secrets.token_urlsafe(32) for name, _ in PEOPLE}
    json.dump(dict(target=target, accounts=accounts), file)
    file.flush()
    os.fsync(file.fileno())
    return accounts


def provision(target, app_env, passwords, dll=DLL):
    before = read_sql(target, """SELECT lower("UserName") FROM "AspNetUsers"
                                  WHERE lower("UserName") LIKE '%@goldtech.example'""").splitlines()
    for name, role in PEOPLE:
        if name not in before:
            subprocess.run(['dotnet', str(dll), '--provision'], check=True, timeout=30,
                           env=app_env | dict(GOLDTECH_PILOT_USERNAME=name, GOLDTECH_PILOT_PASSWORD=passwords[name],
                                              GOLDTECH_PILOT_ROLE=role), stdout=subprocess.DEVNULL,
                           stderr=subprocess.DEVNULL)


def account_ids(target, *, require_all=True):
    records = read_sql(target, """
        SELECT coalesce(json_object_agg(name, data), '{}') FROM (
          SELECT lower(u."UserName") AS name,
                 json_build_object('id', u."Id", 'enabled', u."Enabled",
                                   'roles', array_remove(array_agg(r."Name"), NULL)) AS data
          FROM "AspNetUsers" u LEFT JOIN "AspNetUserRoles" ur ON ur."UserId" = u."Id"
          LEFT JOIN "AspNetRoles" r ON ur."RoleId" = r."Id"
          WHERE lower(u."UserName") LIKE '%@goldtech.example'
          GROUP BY u."Id"
        ) AS accounts
        """)
    accounts = json.loads(records)
    validate_account_names(set(accounts), {name for name, _ in PEOPLE}, require_all=require_all)
    if any(not accounts[name]['enabled'] or accounts[name]['roles'] != [role]
           for name, role in PEOPLE if name in accounts):
        raise ValueError('Existing demo provision does not have the expected account roles')
    return {name: account['id'] for name, account in accounts.items()}


class ApiError(ValueError):
    def __init__(self, status, operation):
        self.status = status
        super().__init__(f'API returned HTTP {status} for {operation}')


class Api:
    def __init__(self, port, cert):
        self.port = port
        self.context = ssl.create_default_context(cafile=cert)
        self.tokens = {}

    def request(self, path, actor=None, payload=None, key=None, etag=None):
        headers = {'Content-Type': 'application/json'}
        if actor is not None:
            headers['Authorization'] = 'Bearer ' + self.tokens[actor]
        if key is not None:
            headers['Idempotency-Key'] = PREFIX + key
        if etag is not None:
            headers['If-Match'] = f'"{etag}"'
        connection = http.client.HTTPSConnection('localhost', self.port, context=self.context, timeout=15)
        try:
            connection.request('GET' if payload is None else 'POST', path, body=None if payload is None else
                               json.dumps(payload), headers=headers)
            result = connection.getresponse()
            body = result.read()
            if not 200 <= result.status < 300:
                raise ApiError(result.status, path.split('?')[0])
            return json.loads(body) if body else None
        finally:
            connection.close()

    def login(self, name, role, password):
        for attempt in range(2):
            try:
                response = self.request('/api/v1/auth/login', payload=dict(username=name, password=password))
                break
            except ApiError as error:
                if error.status != 429 or attempt:
                    raise
                time.sleep(61)
        self.tokens[name] = response['accessToken']
        me = self.request('/api/v1/auth/me', name)
        if set(me['roles']) != {role}:
            raise ValueError('Existing named demo account has an unexpected role')
        return me['id']

    def list(self, path, actor, cursor_kind='after'):
        cursor = None
        seen = set()
        while True:
            query = {'limit': 100}
            if cursor is not None:
                query[cursor_kind] = cursor
            page = self.request('/api/v1' + path + '?' + urllib.parse.urlencode(query), actor)
            yield from page['items']
            cursor = page['nextCursor']
            if cursor is None:
                return
            if cursor in seen:
                raise ValueError('API returned a repeated page cursor')
            seen.add(cursor)

    def write(self, path, actor, payload, key, record=None):
        return self.request('/api/v1' + path, actor, payload, key, None if record is None else record['version'])


def seed_index(items, field):
    existing = {}
    for row in items:
        label = row[field]
        if not label.startswith(PREFIX):
            continue
        if label in existing:
            raise ValueError('Duplicate seed label. Inspect the staging records before retrying')
        existing[label] = row
    return existing


def asset_seed(api, users, supervisor, administrator, technicians):
    assets = seed_index(api.list(ASSETS, administrator), 'description')
    for i in range(1, TOTALS['assets'] + 1):
        title = PREFIX + f'A{i:03} ' + ('Receiving desktop', 'Barcode scanner', 'Dispatch label printer',
                                       'Inventory laptop', 'Sales monitor')[i % 5]
        team = TEAMS[i % len(TEAMS)]
        technician = technicians[i % len(technicians)]
        custodian = PEOPLE[(i - 1) % 30][0]
        asset = assets.get(title)
        if asset is None:
            asset = api.write(ASSETS, administrator, dict(description=title, condition='Serviceable',
                              specifications='Fictional inventory sample with documented location',
                              location=f'Synthetic Quezon City office / {team.title()}'), f'asset-{i}')
        if not asset['serviceTag'].startswith('GT-AST-'):
            raise ValueError('Expected an API-issued service tag')
        path = ASSETS + '/' + asset['id']
        if asset['custodianId'] is None:
            asset = api.write(path + '/custody', administrator, dict(userId=users[custodian],
                              note='Synthetic custody acknowledged at the office desk'), f'custody-{i}', asset)
        if i % 3:
            continue
        if asset['technicianId'] is None:
            asset = api.write(path + '/technician-assignment', supervisor, dict(technicianId=users[technician]),
                              f'asset-assign-{i}', asset)
        if asset['technicianId'] != users[technician]:
            continue  # An operator changed the assignment after seeding.
        inspection = f'{PREFIX}I{i:03} Gumagana ang unit pagkatapos linisin. Hindi pa nasuri ang backup power.'
        if not any(row['observation'] == inspection for row in api.list(path + '/inspections', technician)):
            asset = api.write(path + '/inspections', technician,
                              dict(observation=inspection, conditionObserved='Serviceable'), f'inspection-{i}', asset)
        if i % 15 == 0:
            note = f'{PREFIX}C{i:03} Cable fitted in the spare slot. Handoff test pending.'
            if not any(row['notes'] == note for row in api.list(path + '/component-changes', technician)):
                api.write(path + '/component-changes', technician, dict(notes=note, slot='Spare',
                          newComponent=dict(category='Cable', serialNumber=f'{PREFIX}PART{i:03}')),
                          f'component-{i}', asset)


ISSUES = (
    ('Dispatch printer queue paused', 'The label printer paused during morning dispatch. Manual reprint works.'),
    ('Receiving workstation dark screen', 'Umiilaw ang CPU pero black screen pa rin. Hindi pa nasuri ang monitor cable.'),
    ('Sales upload stalled', 'Nag-timeout ang upload after the second retry. Hindi pa confirmed ang network fault.'),
    ('Scanner reads unevenly', 'Hindi nabasa ang tatlong label sa receiving. Nabasa ang test card gamit ang spare reader.'),
)


def ticket_seed(api, users, supervisor, technicians):
    tickets = seed_index(api.list(TICKETS, supervisor, 'cursor'), 'title')
    for i in range(1, TOTALS['tickets'] + 1):
        subject, description = ISSUES[i % len(ISSUES)]
        title = f'{PREFIX}T{i:03} {subject}'
        requester = PEOPLE[(i - 1) % 30][0]
        technician = technicians[i % len(technicians)]
        ticket = tickets.get(title)
        if ticket is None:
            ticket = api.write(TICKETS, supervisor, dict(title=title, description=description,
                               sourceChannel=('Phone', 'WalkIn', 'Viber', 'VoIP')[i % 4],
                               requesterId=users[requester]), f'ticket-{i}')
        path = TICKETS + '/' + ticket['id']
        depth = i % 5
        if depth >= 1 and ticket['status'] == 'Open':
            ticket = api.write(path + '/assign', supervisor, dict(technicianId=users[technician]),
                               f'ticket-assign-{i}', ticket)
        if depth >= 2 and ticket['status'] == 'Assigned' and ticket['technicianId'] == users[technician]:
            ticket = api.write(path + '/start', technician, {}, f'ticket-start-{i}', ticket)
        if depth < 3 or ticket['technicianId'] != users[technician] or ticket['workCycle'] != 1:
            continue
        resolution = f'{PREFIX}RES{i:03} Spare workflow checked and available for the next shift.'
        if ticket['status'] == 'InProgress':
            note = f'{PREFIX}W{i:03} Reproduced the report on a synthetic bench setup. Spare route verified.'
            if not any(event['action'] == 'worklogs' and event['text'] == note
                       for event in api.list(path + '/history', technician)):
                ticket = api.write(path + '/worklogs', technician, dict(text=note), f'worklog-{i}', ticket)
            if ticket['verifiedDiagnosisId'] is None:
                ticket = api.write(path + '/diagnosis', technician,
                                   dict(diagnosis='Bench test isolated the issue to the selected workstation.',
                                        evidence='Comparison on the spare workstation passed the scripted check.',
                                        causeStatus='CauseUnconfirmed', outcomeStatus='WorkaroundApplied'),
                                   f'diagnosis-{i}', ticket)
            ticket = api.write(path + '/resolve', technician, dict(text=resolution), f'resolve-{i}', ticket)
        if depth == 4 and ticket['status'] == 'Resolved' and any(
                event['action'] == 'resolve' and event['text'] == resolution
                for event in api.list(path + '/history', technician)):
            api.write(path + '/close', requester, {}, f'close-{i}', ticket)


def rma_seed(api, users, supervisor, staff, technicians):
    existing = {}
    for row in api.list(RMA, staff):
        reference = row['product']['customerReference']
        if reference.startswith(PREFIX):
            if reference in existing:
                raise ValueError('Duplicate demo RMA reference')
            existing[reference] = row['case']
    for i in range(1, TOTALS['rma_cases'] + 1):
        reference = f'{PREFIX}R{i:03}'
        technician = technicians[i % len(technicians)]
        case = existing.get(reference)
        if case is None:
            case = api.write(RMA, staff, dict(customerReference=reference, model=('Demo reader', 'Demo printer')[i % 2],
                             serialNumber=f'{PREFIX}EXT{i:03}', reportedIssue=ISSUES[i % len(ISSUES)][1],
                             intakeCondition='Synthetic package received with cable'), f'rma-{i}')['case']
        path = RMA + '/' + case['id']
        depth = i % 4
        if depth >= 1 and case['status'] == 'Received':
            case = api.write(path + '/assign', supervisor, dict(technicianId=users[technician]),
                             f'rma-assign-{i}', case)['case']
        if depth >= 2 and case['status'] == 'Assigned' and case['technicianId'] == users[technician]:
            case = api.write(path + '/start', technician, {}, f'rma-start-{i}', case)['case']
        if depth >= 2 and case['status'] == 'Assessing' and case['technicianId'] == users[technician]:
            if not case['findings']:
                case = api.write(path + '/assessment', technician,
                                 dict(findings='Observed intermittent output at the bench.',
                                      disposition='Return with recorded findings',
                                      evidence='Synthetic bench observation only. Warranty status unconfirmed.'),
                                 f'rma-assess-{i}', case)['case']
            case = api.write(path + '/complete', technician, {}, f'rma-complete-{i}', case)['case']
        if depth == 3 and case['status'] == 'Assessed':
            api.write(path + '/release', staff, dict(recipientReference=f'{PREFIX}RECIPIENT{i:03}',
                      externalApprovalReference=f'{PREFIX}FICTIONAL-PAPER{i:03}'), f'rma-release-{i}', case)


def run_seed(api, users, passwords):
    closer_names = {PEOPLE[(i - 1) % 30][0] for i in range(4, TOTALS['tickets'] + 1, 5)}
    for name, role in PEOPLE:
        if role != 'Requester' or name in closer_names:
            if api.login(name, role, passwords[name]) != users[name]:
                raise ValueError('Login resolved to an unexpected account')
    by_role = {role: name for name, role in PEOPLE}
    supervisor, administrator, staff = (by_role[role] for role in ('Supervisor', 'AssetAdmin', 'ServiceStaff'))
    technicians = [name for name, role in PEOPLE if role == 'Technician']
    asset_seed(api, users, supervisor, administrator, technicians)
    ticket_seed(api, users, supervisor, technicians)
    rma_seed(api, users, supervisor, staff, technicians)
    counts = dict(employees=len(users),
                  assets=len(seed_index(api.list(ASSETS, administrator), 'description')),
                  tickets=len(seed_index(api.list(TICKETS, supervisor, 'cursor'), 'title')),
                  rma_cases=sum(row['product']['customerReference'].startswith(PREFIX) for row in api.list(RMA, staff)))
    if counts != TOTALS:
        raise ValueError('Seed verification did not match the expected inventory')
    for actor in api.tokens:
        api.request('/api/v1/auth/logout', actor, {})
    print(json.dumps(counts, sort_keys=True))


def verify_local_database(target, runtime, system_identifier):
    if read_sql(runtime, """SELECT (current_setting('server_version_num')::int / 10000)::text
                    || '/' || current_user || '/' || current_database()""") != '18/goldtech_runtime/goldtech_synthetic':
        raise ValueError('Runtime database metadata did not match the dedicated staging target')
    identity = read_sql(target, """SELECT current_setting('cluster_name') || chr(9)
                                 || coalesce(current_setting('goldtech.seed_target', true), '') || chr(9)
                                 || (SELECT system_identifier::text FROM pg_control_system())""").split('\t')
    validate_cluster_identity(*identity, system_identifier)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--confirm-target', required=True)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--expected-system-identifier')
    mode.add_argument('--neon', action='store_true')
    parser.add_argument('--credentials', required=True, type=Path)
    parser.add_argument('--api-dll', type=Path, default=DLL)
    args = parser.parse_args()
    dll = args.api_dll.resolve()
    migration = os.environ.get('ConnectionStrings__Database', '')
    runtime = os.environ.get('STAGING_RUNTIME_CONNECTION', '')
    if args.neon:
        from seed_neon_target import resolve, verify_database
        host, marker = resolve(args.confirm_target, os.environ.get('GOLDTECH_NEON_APPROVED_SEED_TARGET', ''))
        connection_confirmation = f'{host}:5432/goldtech_synthetic'
        target = validate_target(migration, connection_confirmation, neon_host=host)
        runtime_target = validate_target(runtime, connection_confirmation, neon_host=host)
        tls = ';SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable'
        migration, runtime = (';'.join(f'{field}="{value}"' for field, value in values.items()) + tls
                              for values in (target, runtime_target))
    else:
        target = validate_target(migration, args.confirm_target)
        runtime_target = validate_target(runtime, args.confirm_target)
    if target['username'] == 'goldtech_runtime' or runtime_target['username'] != 'goldtech_runtime':
        raise ValueError('Separate migration and goldtech_runtime identities are required')
    if not dll.is_file():
        raise ValueError('Build the Release API before starting the seed')
    if args.neon:
        migrations = sorted(path.name.removesuffix('.Designer.cs') for path in
                            (ROOT / 'src/Goldtech.Api/Data/Migrations').glob('*.Designer.cs'))
        verify_database(read_sql, target, runtime_target, marker, migrations)
        account_ids(target, require_all=False)
    else:
        verify_local_database(target, runtime_target, args.expected_system_identifier)
    account_filter = '' if args.neon else """ WHERE lower("UserName") LIKE '%@goldtech.example'"""
    existing_accounts = read_sql(target, 'SELECT lower("UserName") FROM "AspNetUsers"' + account_filter)
    validate_account_names(set(existing_accounts.splitlines()), {name for name, _ in PEOPLE})
    preflight_seed_inventory(target, synthetic_only=args.neon)
    env = {key: value for key, value in os.environ.items() if not key.startswith(
        ('ASPNETCORE_', 'DOTNET_', 'StagingProxy', 'Kestrel', 'Logging__', 'Ai__', 'NEON_', 'GOLDTECH_NEON_'))}
    with open_credentials(args.credentials) as file, tempfile.TemporaryDirectory(prefix='goldtech-seed-') as scratch:
        passwords = credentials(file, args.confirm_target)
        cert, key = Path(scratch) / 'cert.pem', Path(scratch) / 'key.pem'
        subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', str(key),
                        '-out', str(cert), '-days', '1', '-subj', '/CN=localhost',
                        '-addext', 'subjectAltName=DNS:localhost'], stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL, check=True, timeout=15)
        provision(target, env | {'ConnectionStrings__Database': migration}, passwords, dll)
        users = account_ids(target)
        with socket.socket() as address:
            address.bind(('127.0.0.1', 0))
            port = address.getsockname()[1]
        api_env = env | {'ConnectionStrings__Database': runtime, 'ASPNETCORE_ENVIRONMENT': 'Staging',
                         'ASPNETCORE_Kestrel__Certificates__Default__Path': str(cert),
                         'ASPNETCORE_Kestrel__Certificates__Default__KeyPath': str(key),
                         'AllowedHosts': 'localhost', 'Ai__Enabled': 'false'}
        with subprocess.Popen(['dotnet', str(dll), '--urls', f'https://127.0.0.1:{port}'], cwd=scratch,
                              env=api_env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as server:
            try:
                api = Api(port, cert)
                for _ in range(90):
                    if server.poll() is not None:
                        break
                    try:
                        api.request('/health/ready')
                        break
                    except (OSError, ApiError):
                        time.sleep(0.2)
                else:
                    raise ValueError('Seed API readiness timed out')
                if server.poll() is not None:
                    raise ValueError('Seed API exited before readiness')
                run_seed(api, users, passwords)
            finally:
                if server.poll() is None:
                    server.terminate()
                    try:
                        server.wait(timeout=10)
                    except subprocess.TimeoutExpired:
                        server.kill()


if __name__ == '__main__':
    try:
        main()
    except ApiError as error:
        sys.exit(str(error))
    except (OSError, ValueError, KeyError, subprocess.SubprocessError):
        sys.exit('Synthetic seed stopped. Verify the target, staging roles and credential file before retrying.')
