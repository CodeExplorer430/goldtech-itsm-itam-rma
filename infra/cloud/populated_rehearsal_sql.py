"""SQL fixtures and container/branch harness helpers for populated release rehearsals."""
from datetime import datetime, timezone
import re
import secrets

from infra.cloud import populated_restore as restore
from infra.cloud.render_release import STRICT_CSP

BASELINE_MIGRATIONS = (
    '20261101120408_InitialPilot',
    '20261101204204_VerifiedDiagnosis',
    '20261102125235_ProductService',
    '20261102125255_AssetRegistry',
    '20261103011048_AssetTechnicalHistory',
    '20261103011353_AcceptedDraftOrigins',
)
MISSING_MIGRATION = '20261211003500_PracticalWorkflowAlignment'

POPULATE_SCHEMA_SQL = """
CREATE TABLE public."__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
CREATE TABLE public."AspNetRoles" ("Id" uuid PRIMARY KEY, "Name" varchar(256));
CREATE TABLE public."AspNetUsers" ("Id" uuid PRIMARY KEY, "UserName" varchar(256) NOT NULL, "Enabled" boolean NOT NULL DEFAULT true, "SecurityStamp" text NOT NULL DEFAULT 'seed-stamp', "ConcurrencyStamp" text NOT NULL DEFAULT 'seed-conc');
CREATE TABLE public."AspNetUserRoles" ("UserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "RoleId" uuid NOT NULL REFERENCES public."AspNetRoles"("Id"), PRIMARY KEY ("UserId", "RoleId"));
CREATE TABLE public."AccountCredentials" ("Id" uuid PRIMARY KEY, "TargetUserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "IssuedByUserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Purpose" varchar(32) NOT NULL, "SecretHash" varchar(64) NOT NULL UNIQUE, "TargetSecurityStamp" varchar(128) NOT NULL, "IssuedAt" timestamptz NOT NULL, "ExpiresAt" timestamptz NOT NULL, "ConsumedAt" timestamptz, "RevokedAt" timestamptz, "FailedAttempts" int NOT NULL DEFAULT 0);
CREATE TABLE public."Sessions" ("Id" uuid PRIMARY KEY, "UserId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "TokenHash" text NOT NULL UNIQUE);
CREATE TABLE public."Commands" ("Id" bigint PRIMARY KEY, "ActorId" uuid NOT NULL, "Operation" text NOT NULL, "Key" text NOT NULL, "ExpiresAt" timestamptz NOT NULL DEFAULT (NOW() + interval '1 day'));
CREATE TABLE public."Tickets" ("Id" uuid PRIMARY KEY, "RequesterId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Title" varchar(200) NOT NULL, "Status" text NOT NULL, "Version" bigint NOT NULL DEFAULT 1, "WorkCycle" int NOT NULL DEFAULT 1);
CREATE TABLE public."Diagnoses" ("Id" uuid PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "WorkCycle" int NOT NULL, "VerifiedBy" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Text" text NOT NULL, "Evidence" text NOT NULL);
CREATE TABLE public."Events" ("Id" bigint PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "ActorId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Action" text NOT NULL, "Text" text);
CREATE TABLE public."SecurityEvents" ("Id" bigint PRIMARY KEY, "ActorId" uuid NOT NULL, "Action" text NOT NULL);
CREATE TABLE public."DraftOrigins" ("Id" uuid PRIMARY KEY, "TicketId" uuid NOT NULL REFERENCES public."Tickets"("Id"), "ActorId" uuid NOT NULL REFERENCES public."AspNetUsers"("Id"), "Operation" varchar(40) NOT NULL);
CREATE TABLE public."InternalAssets" ("Id" uuid PRIMARY KEY, "ServiceTag" text NOT NULL UNIQUE, "Status" text NOT NULL);
CREATE TABLE public."AssetComponents" ("Id" uuid PRIMARY KEY, "Category" text NOT NULL, "SerialNumber" text NOT NULL);
CREATE TABLE public."ComponentInstallations" ("Id" uuid PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "ComponentId" uuid NOT NULL REFERENCES public."AssetComponents"("Id"), "Slot" text NOT NULL);
CREATE TABLE public."AssetHistory" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Action" text NOT NULL);
CREATE TABLE public."AssetInspections" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Summary" text NOT NULL);
CREATE TABLE public."ComponentChanges" ("Id" bigint PRIMARY KEY, "AssetId" uuid NOT NULL REFERENCES public."InternalAssets"("Id"), "Notes" text NOT NULL);
CREATE TABLE public."CustomerProducts" ("Id" uuid PRIMARY KEY, "Model" text NOT NULL, "SerialNumber" text NOT NULL);
CREATE TABLE public."ProductServiceCases" ("Id" uuid PRIMARY KEY, "CustomerProductId" uuid NOT NULL REFERENCES public."CustomerProducts"("Id"), "CaseNumber" text NOT NULL UNIQUE);
CREATE TABLE public."RmaRecords" ("Id" uuid PRIMARY KEY, "CaseId" uuid NOT NULL REFERENCES public."ProductServiceCases"("Id"), "Status" text NOT NULL);
CREATE TABLE public."ProductServiceEvents" ("Id" bigint PRIMARY KEY, "CaseId" uuid NOT NULL REFERENCES public."ProductServiceCases"("Id"), "Action" text NOT NULL);
CREATE SEQUENCE public."AssetServiceTags" START WITH 1 INCREMENT BY 1;
CREATE SEQUENCE public.product_service_number START WITH 1 INCREMENT BY 1;
SELECT setval('public."AssetServiceTags"', 85, true);
SELECT setval('public.product_service_number', 24, true);
CREATE SCHEMA goldtech_operations;
REVOKE ALL ON SCHEMA goldtech_operations FROM PUBLIC;
CREATE TABLE goldtech_operations.seed_target (singleton boolean PRIMARY KEY CHECK (singleton), marker text NOT NULL);
INSERT INTO goldtech_operations.seed_target VALUES (true, 'goldtech-neon-synthetic-v1/rehearsal/br-rehearsal/goldtech_synthetic');
INSERT INTO public."__EFMigrationsHistory" VALUES
  ('20261101120408_InitialPilot', '10.0.0'),
  ('20261101204204_VerifiedDiagnosis', '10.0.0'),
  ('20261102125235_ProductService', '10.0.0'),
  ('20261102125255_AssetRegistry', '10.0.0'),
  ('20261103011048_AssetTechnicalHistory', '10.0.0'),
  ('20261103011353_AcceptedDraftOrigins', '10.0.0');
INSERT INTO public."AspNetRoles" VALUES ('00000000-0000-4000-8000-000000000001', 'Technician'), ('00000000-0000-4000-8000-000000000002', 'Requester');
INSERT INTO public."AspNetUsers" VALUES ('10000000-0000-4000-8000-000000000001', 'tech-01@goldtech.example', true, 'stamp-tech-01', 'conc-tech-01'), ('10000000-0000-4000-8000-000000000002', 'sales-01@goldtech.example', true, 'stamp-sales-01', 'conc-sales-01');
INSERT INTO public."AspNetUserRoles" VALUES ('10000000-0000-4000-8000-000000000001', '00000000-0000-4000-8000-000000000001'), ('10000000-0000-4000-8000-000000000002', '00000000-0000-4000-8000-000000000002');
INSERT INTO public."AccountCredentials" VALUES ('25000000-0000-4000-8000-000000000001', '10000000-0000-4000-8000-000000000002', '10000000-0000-4000-8000-000000000001', 'password_reset', 'rehearsal-reset-hash-01', 'stamp-sales-01', NOW(), NOW() + interval '20 minutes', NULL, NULL, 0);
INSERT INTO public."Sessions" VALUES ('20000000-0000-4000-8000-000000000001', '10000000-0000-4000-8000-000000000001', 'hash-tech-01');
INSERT INTO public."Commands" ("Id", "ActorId", "Operation", "Key", "ExpiresAt") VALUES (1, '10000000-0000-4000-8000-000000000001', 'create_ticket', 'idem-1', NOW() + interval '1 day');
INSERT INTO public."Tickets" VALUES ('11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000002', 'Synthetic workstation fan fault', 'InProgress', 2, 1);
INSERT INTO public."Diagnoses" VALUES ('30000000-0000-4000-8000-000000000001', '11111111-1111-4111-8111-111111111111', 1, '10000000-0000-4000-8000-000000000001', 'CPU fan bearing worn', 'Measured 0 RPM under load');
INSERT INTO public."Events" VALUES (1, '11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000002', 'Created', 'Initial synthetic intake');
INSERT INTO public."SecurityEvents" VALUES (1, '10000000-0000-4000-8000-000000000001', 'LoginSucceeded');
INSERT INTO public."DraftOrigins" VALUES ('40000000-0000-4000-8000-000000000001', '11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000001', 'work_log');
INSERT INTO public."InternalAssets" VALUES ('50000000-0000-4000-8000-000000000001', 'GT-0085', 'Assigned');
INSERT INTO public."AssetComponents" VALUES ('51000000-0000-4000-8000-000000000001', 'SSD', 'SYN-SSD-001');
INSERT INTO public."ComponentInstallations" VALUES ('52000000-0000-4000-8000-000000000001', '50000000-0000-4000-8000-000000000001', '51000000-0000-4000-8000-000000000001', 'M2-1');
INSERT INTO public."AssetHistory" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Registered');
INSERT INTO public."AssetInspections" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Synthetic intake check passed');
INSERT INTO public."ComponentChanges" VALUES (1, '50000000-0000-4000-8000-000000000001', 'Installed initial synthetic SSD');
INSERT INTO public."CustomerProducts" VALUES ('60000000-0000-4000-8000-000000000001', 'SynthBook 14', 'CP-SYN-001');
INSERT INTO public."ProductServiceCases" VALUES ('61000000-0000-4000-8000-000000000001', '60000000-0000-4000-8000-000000000001', 'RMA-0024');
INSERT INTO public."RmaRecords" VALUES ('62000000-0000-4000-8000-000000000001', '61000000-0000-4000-8000-000000000001', 'Assessed');
INSERT INTO public."ProductServiceEvents" VALUES (1, '61000000-0000-4000-8000-000000000001', 'Received');
"""

GRANTS_SQL = """
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO goldtech_runtime;
GRANT USAGE ON SCHEMA goldtech_operations TO goldtech_runtime;
GRANT SELECT ON goldtech_operations.seed_target TO goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM goldtech_runtime;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM goldtech_runtime;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM goldtech_runtime;
GRANT SELECT ON public."__EFMigrationsHistory", public."AspNetRoles" TO goldtech_runtime;
GRANT SELECT, INSERT, UPDATE ON public."AspNetUsers" TO goldtech_runtime;
GRANT SELECT, INSERT, DELETE ON public."AspNetUserRoles" TO goldtech_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON public."AccountCredentials", public."Sessions" TO goldtech_runtime;
GRANT SELECT, INSERT, DELETE ON public."Commands" TO goldtech_runtime;
GRANT SELECT, INSERT, UPDATE ON public."Tickets", public."InternalAssets", public."ComponentInstallations",
    public."ProductServiceCases", public."RmaRecords" TO goldtech_runtime;
GRANT SELECT, INSERT ON public."Events", public."SecurityEvents", public."Diagnoses", public."DraftOrigins",
    public."AssetHistory", public."AssetInspections", public."ComponentChanges", public."ProductServiceEvents",
    public."AssetComponents", public."CustomerProducts" TO goldtech_runtime;
GRANT USAGE ON SEQUENCE public."AssetServiceTags", public.product_service_number TO goldtech_runtime;
"""

MISSING_MIGRATION_SQL = f"""
BEGIN;
ALTER TABLE public."AspNetUsers" ADD COLUMN "DisplayName" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "Department" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "EquipmentReference" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "Location" character varying(120);
ALTER TABLE public."Tickets" ADD COLUMN "PendingNote" character varying(1000);
ALTER TABLE public."Tickets" ADD COLUMN "PendingReason" character varying(40);
ALTER TABLE public."Diagnoses" ADD COLUMN "CauseStatus" character varying(32) NOT NULL DEFAULT 'ConfirmedCause';
ALTER TABLE public."Diagnoses" ADD COLUMN "OutcomeStatus" character varying(32) NOT NULL DEFAULT 'VerifiedResolved';
INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('{MISSING_MIGRATION}', '10.0.0');
COMMIT;
"""


class SimulatedRender:
    def __init__(self, manifest):
        self.service_id = manifest['service']
        self.origin = 'https://synthetic-rehearsal.onrender.com'
        self.suspended = 'not_suspended'
        self.image = manifest['current_image']
        self.deploy_id = manifest['current_deploy']
        self.fail_mode = None
        self.env = {
            'ASPNETCORE_ENVIRONMENT': 'Staging',
            'ConnectionStrings__Database': (
                'Host=ep-rehearsal.test.aws.neon.tech;Database=goldtech_synthetic;'
                'Username=goldtech_runtime;Password=example;SSL Mode=VerifyFull;'
                'Channel Binding=Require;GSS Encryption Mode=Disable'
            ),
            'Ai__Enabled': 'false',
            'Ai__AllowExternalSynthetic': 'false',
            'Ai__SyntheticDataOnly': 'false',
            'RenderIngress__Host': 'synthetic-rehearsal.onrender.com',
        }

    def service(self, service_id):
        assert service_id == self.service_id
        return {'id': self.service_id, 'suspended': self.suspended, 'imagePath': self.image}, self.origin

    def environment(self, service_id):
        return dict(self.env)

    def current(self, service_id):
        return [{'id': self.deploy_id, 'status': 'live',
                 'image': {'ref': self.image, 'sha': self.image.split('@')[1]}}]

    def set_suspended(self, service_id, flag):
        self.suspended = 'suspended' if flag else 'not_suspended'

    def deploy(self, service_id, image, settings, ledger, phase):
        if self.fail_mode == 'deploy':
            raise ValueError('Injected Render deployment failure')
        if self.fail_mode == 'unknown_outcome':
            raise ValueError('Prior Render deploy request has an unknown outcome')
        self.image = image
        self.env = dict(settings)
        self.suspended = 'not_suspended'
        self.deploy_id = {
            'populated-closed': 'dep-reh000',
            'populated': 'dep-reh001',
            'recovery-closed': 'dep-rec000',
            'recovery': 'dep-rec001',
            'release': 'dep-rel001',
            'recovery-release': 'dep-recrel001',
        }.get(phase, 'dep-reh000' if phase.endswith('-closed') else 'dep-reh001')
        return self.deploy_id


def make_rehearsal_smoke(render):
    class _Smoke:
        def __init__(self, origin):
            self.origin = origin

        def wait_ready(self, *, expected_status=None):
            if render.suspended != 'not_suspended':
                raise ValueError('Render edge readiness timed out')
            self.call('/health/live', {200})
            _, body = self.call('/health/ready', {200})
            if expected_status is not None and (not isinstance(body, dict) or body.get('status') != expected_status):
                raise ValueError(f'Render /health/ready returned unexpected status (expected {expected_status})')

        def call(self, path, expected, *, payload=None, headers=None, method=None, origin=None):
            if origin and origin.startswith('http://'):
                status, hdrs, body = 301, {'Location': self.origin}, None
            elif headers and headers.get('Host') == 'rejected.invalid':
                status, hdrs, body = 400, {}, None
            elif path == '/health/live':
                status, hdrs, body = (200, {'Content-Type': 'application/json'}, {'status': 'up'}) \
                    if render.suspended == 'not_suspended' else (503, {}, None)
            elif path == '/health/ready':
                if render.suspended != 'not_suspended':
                    status, hdrs, body = 503, {}, None
                elif render.env.get('MaintenanceBarrier__Mode') == 'closed':
                    status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'status': 'maintenance_bootstrap'}
                else:
                    status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'status': 'ready'}
            elif path == '/openapi/v1.json':
                status, hdrs, body = 404, {}, None
            elif path == '/':
                status, hdrs, body = 200, {
                    'Strict-Transport-Security': 'max-age=31536000',
                    'X-Content-Type-Options': 'nosniff',
                    'Referrer-Policy': 'no-referrer',
                    'Cache-Control': 'no-store',
                    'Content-Security-Policy': STRICT_CSP,
                    'Permissions-Policy': 'camera=(), microphone=(), geolocation=()',
                }, None
            elif path == '/api/v1/auth/login':
                if render.env.get('MaintenanceBarrier__Mode') in ('canary', 'closed'):
                    status, hdrs, body = 503, {'Content-Type': 'application/problem+json'}, {
                        'status': 503, 'title': 'Service temporarily unavailable', 'code': 'maintenance_barrier',
                    }
                else:
                    status, hdrs, body = 400, {'Content-Type': 'application/problem+json'}, {
                        'status': 400, 'title': 'Invalid login input', 'code': 'http_400',
                    }
            else:
                status, hdrs, body = 404, {}, None
            if status not in expected:
                raise ValueError(f'Render smoke request returned unexpected HTTP {status}')
            return hdrs, body

        def edge(self):
            self.wait_ready(expected_status='ready')
            self.call('/api/v1/auth/login', {400}, payload={'username': '', 'password': ''})

    return _Smoke


def validate_disposable_neon_branch(branch, manifest):
    """Ensure Neon rehearsal targets ONLY an expiring disposable child branch, never staging/parent."""
    if (not isinstance(branch, dict)
            or branch.get('id') in (None, manifest['branch'], manifest['parent_branch'])
            or not re.fullmatch(r'br-[a-z0-9-]+', str(branch.get('id', '')))
            or branch.get('parent_id') != manifest['branch']
            or branch.get('default') is not False
            or branch.get('current_state') != 'ready'
            or not str(branch.get('name', '')).startswith('goldtech-populated-rehearsal-')
            or not isinstance(branch.get('expires_at'), str)):
        raise ValueError('Disposable Neon rehearsal branch does not satisfy isolation policy')
    if datetime.fromisoformat(branch['expires_at'].replace('Z', '+00:00')) <= datetime.now(timezone.utc):
        raise ValueError('Disposable Neon rehearsal branch is already expired')


def start_local_pg18(seed_marker=None):
    nonce = secrets.token_hex(16)
    name = 'goldtech-populated-rehearsal-' + nonce
    label = 'org.goldtech.populated-rehearsal'
    created = restore._docker_run(
        ['docker', 'create', '--name', name, '--label', f'{label}={nonce}',
         '--network', 'none', '-e', 'POSTGRES_HOST_AUTH_METHOD=trust', restore.POSTGRES],
        'Create isolated rehearsal source container',
    ).decode('ascii').strip()
    if not re.fullmatch(r'[0-9a-f]{64}', created):
        raise ValueError('Rehearsal container returned an invalid ID')
    restore._docker_run(['docker', 'start', created], 'Start rehearsal source container')
    restore._docker_run(
        ['docker', 'exec', created, 'sh', '-ec',
         'for i in $(seq 1 30); do pg_isready -h 127.0.0.1 -U postgres >/dev/null && exit 0; sleep 1; done; exit 1'],
        'Wait for rehearsal source PostgreSQL readiness',
    )
    restore._docker_run(
        ['docker', 'exec', '-i', created, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres'],
        'Create rehearsal owner role and database',
        data=(
            f'CREATE ROLE {restore.OWNER} LOGIN INHERIT CREATEDB CREATEROLE NOSUPERUSER NOREPLICATION NOBYPASSRLS;\n'
            f'GRANT pg_signal_backend TO {restore.OWNER};\n'
            f'CREATE DATABASE {restore.DATABASE} OWNER {restore.OWNER};\n'
        ).encode('utf-8'),
    )
    schema_sql = POPULATE_SCHEMA_SQL
    if seed_marker:
        schema_sql = schema_sql.replace(
            'goldtech-neon-synthetic-v1/rehearsal/br-rehearsal/goldtech_synthetic', seed_marker,
        )
    restore._docker_run(
        ['docker', 'exec', '-i', created, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1',
         '-U', restore.OWNER, '-d', restore.DATABASE],
        'Create runtime role and populate realistic pre-migration rehearsal dataset',
        data=(
            f'CREATE ROLE {restore.RUNTIME} LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;\n'
            f'REVOKE CONNECT, TEMPORARY ON DATABASE {restore.DATABASE} FROM PUBLIC;\n'
            f'GRANT CONNECT ON DATABASE {restore.DATABASE} TO {restore.RUNTIME};\n'
            + schema_sql + GRANTS_SQL
        ).encode('utf-8'),
    )
    return created, label, nonce


def cleanup_container(container_id, label, nonce):
    if container_id is None and label and nonce:
        try:
            matches = restore._docker_run(
                ['docker', 'ps', '-aq', '--no-trunc', '--filter', f'label={label}={nonce}'],
                'Find rehearsal container',
            ).decode('ascii').splitlines()
            if len(matches) == 1 and re.fullmatch(r'[0-9a-f]{64}', matches[0]):
                container_id = matches[0]
        except ValueError:
            pass
    if container_id is not None:
        restore._docker_run(['docker', 'rm', '-fv', container_id], 'Remove rehearsal source container')
