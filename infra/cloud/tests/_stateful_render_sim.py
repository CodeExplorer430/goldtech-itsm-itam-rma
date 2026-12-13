"""Stateful Render API simulator and tracked database harness for release fault-injection tests."""
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import subprocess

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_release as release
from infra.cloud import populated_restore as restore
from infra.cloud.durable_evidence import Ledger, canonical
from infra.cloud.render_release import POPULATED_NAME, Render, STRICT_CSP


class TrackedDatabase:
    """In-memory PostgreSQL model recording every runtime-role unlock alongside Render events."""

    def __init__(self, expected_migrations, timeline):
        self.migrations = list(expected_migrations)
        self.timeline = timeline
        self.runtime_can_login = True
        self.runtime_has_connect = True
        self.public_has_connect = False
        self.non_operator_sessions = 0
        self.active_migration_app = None
        self.terminated_apps = []
        self.extra_cols = False
        self.fail_on_lock = False
        self.render_ref = None

    def _snapshot_state(self):
        sim = self.render_ref
        return {
            'runtime_can_login': self.runtime_can_login,
            'runtime_has_connect': self.runtime_has_connect,
            'live_image': sim.live_container_image if sim else None,
            'live_mode': sim.live_container_env.get('MaintenanceBarrier__Mode') if sim else None,
            'suspended': sim.suspended if sim else None,
        }

    def exec_sql(self, query):
        if 'application_name =' in query and 'pg_terminate_backend' in query:
            for part in query.splitlines():
                if "application_name = '" in part:
                    app = part.split("application_name = '", 1)[1].split("'", 1)[0]
                    self.terminated_apps.append(app)
                    if self.active_migration_app == app:
                        self.active_migration_app = None
                        self.non_operator_sessions = max(0, self.non_operator_sessions - 1)
            return ''
        if 'ALTER ROLE goldtech_runtime NOLOGIN' in query:
            if self.fail_on_lock:
                raise ValueError('Simulated DB lock failure')
            self.runtime_can_login = False
            self.runtime_has_connect = False
            self.public_has_connect = False
            self.timeline.append(('db_lock', self._snapshot_state()))
            return ''
        if 'ALTER ROLE goldtech_runtime LOGIN' in query:
            self.runtime_can_login = True
            self.runtime_has_connect = True
            self.public_has_connect = False
            self.timeline.append(('db_unlock', self._snapshot_state()))
            return ''
        if 'runtime_can_login' in query:
            return json.dumps({
                'runtime_can_login': self.runtime_can_login,
                'runtime_has_connect': self.runtime_has_connect,
                'public_has_connect': self.public_has_connect,
                'non_operator_sessions': self.non_operator_sessions,
                'prepared_xacts': 0,
                'unexpected_login_connectors': 0,
            })
        if 'pg_attribute' in query:
            return json.dumps([
                {'name': t, 'owner': restore.OWNER,
                 'columns': ['Id', 'Name'] + (['Department'] if self.extra_cols and t == 'Tickets' else [])}
                for t in restore.REQUIRED_TABLES
            ])
        if 'row_count' in query:
            return json.dumps({'row_count': 10, 'sha256': '2' * 64})
        if "c.relkind = 'S'" in query:
            return json.dumps(list(restore.REQUIRED_SEQUENCES))
        if 'last_value' in query:
            return json.dumps({'last_value': 42, 'is_called': True})
        if 'pg_constraint' in query:
            return json.dumps([{'name': 'PK_Tickets', 'table_name': 'Tickets', 'kind': 'p', 'definition': 'PRIMARY KEY ("Id")'}])
        if '__EFMigrationsHistory' in query and 'MigrationId' in query:
            return json.dumps(self.migrations)
        if 'goldtech_operations.seed_target' in query and 'CASE' in query:
            return 'goldtech-neon-synthetic-v1/project-example-1234/br-staging-example-1234/goldtech_synthetic'
        if 'database_owner_ok' in query:
            return json.dumps({
                'database_owner_ok': True, 'objects_owned_by_owner': True,
                'runtime_attributes_ok': True, 'runtime_not_privileged_member': True,
                'public_schema_hardened': True, 'migrations_history_readonly': True,
                'audit_tables_append_only': True, 'operations_schema_hardened': True,
            })
        return json.dumps([{'name': 'Tickets', 'owner': restore.OWNER}])


class StatefulRenderSimulator(Render):
    """Real Render subclass overriding only api() to model Render's exact state transitions.

    Faithfully separates configured_env vs live_container_env, configured_image_path vs
    live_container_image, and models POST /resume resurrecting the previous live deploy.
    """

    def __init__(self, manifest, host, db, timeline):
        self.workspace = manifest['workspace']
        self.expected_name = POPULATED_NAME
        self.token = 'synthetic'
        self.service_id = manifest['service']
        self.origin = 'https://synthetic-example.onrender.com'
        self.db = db
        self.timeline = timeline
        self.db.render_ref = self
        self.suspended = 'not_suspended'
        self.configured_image_path = manifest['current_image']
        self.live_container_image = manifest['current_image']
        self.configured_env = {
            'ASPNETCORE_ENVIRONMENT': 'Staging',
            'ConnectionStrings__Database': (
                f'Host={host};Database=goldtech_synthetic;Username=goldtech_runtime;'
                'Password=example;SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable'
            ),
            'Ai__Enabled': 'false',
            'Ai__AllowExternalSynthetic': 'false',
            'Ai__SyntheticDataOnly': 'false',
            'RenderIngress__Host': 'synthetic-example.onrender.com',
        }
        self.live_container_env = dict(self.configured_env)
        self.deploys = [{
            'id': manifest['current_deploy'],
            'status': 'live',
            'image': {'ref': manifest['current_image'], 'sha': manifest['current_image'].split('@')[1]},
            'env': dict(self.live_container_env),
        }]
        self.deploy_counter = 0
        self.custom_domains = []
        self.env_groups = []
        self.secret_files = []
        self.fail_on_suspend = False
        self.fail_on_put_env = False
        self.fail_on_deploy_post = None  # None | 'error_before_create' | 'drop_after_create'
        self.fail_deploy_status = None  # e.g. 'update_failed'

    def _record(self, event, extra=None):
        entry = {
            'runtime_can_login': self.db.runtime_can_login,
            'runtime_has_connect': self.db.runtime_has_connect,
            'live_image': self.live_container_image,
            'live_mode': self.live_container_env.get('MaintenanceBarrier__Mode'),
            'configured_mode': self.configured_env.get('MaintenanceBarrier__Mode'),
            'suspended': self.suspended,
        }
        if extra:
            entry |= extra
        self.timeline.append((event, entry))

    def inject_concurrent_deploy(self, image=None):
        self.deploy_counter += 1
        dep_id = f'dep-ext{self.deploy_counter:03d}'
        ref = image or self.configured_image_path
        dep = {'id': dep_id, 'status': 'update_in_progress',
               'image': {'ref': ref, 'sha': ref.split('@')[1]}, 'env': dict(self.configured_env)}
        self.deploys.insert(0, dep)
        return dep_id

    def api(self, path, data=None, method=None):
        if path == f'/services/{self.service_id}' and method is None:
            return {
                'id': self.service_id, 'name': self.expected_name, 'ownerId': self.workspace,
                'type': 'web_service', 'autoDeploy': 'no', 'suspended': self.suspended,
                'imagePath': self.configured_image_path,
                'registryCredential': {'id': 'rgc-example123'},
                'serviceDetails': {
                    'plan': 'free', 'region': 'singapore', 'runtime': 'image',
                    'numInstances': 1, 'healthCheckPath': '/health/ready', 'url': self.origin,
                },
            }
        if path == f'/services/{self.service_id}' and method == 'PATCH':
            self.configured_image_path = data['image']['imagePath']
            self._record('render_patch_image', {'image': self.configured_image_path})
            return {}
        if path.startswith(f'/services/{self.service_id}/custom-domains'):
            return list(self.custom_domains)
        if path.startswith('/env-groups?'):
            return list(self.env_groups)
        if path.startswith(f'/services/{self.service_id}/secret-files'):
            return list(self.secret_files)
        if path.startswith(f'/services/{self.service_id}/env-vars') and method is None:
            return [{'envVar': {'key': k, 'value': v}} for k, v in self.configured_env.items()]
        if path == f'/services/{self.service_id}/env-vars' and method == 'PUT':
            if self.fail_on_put_env:
                raise ValueError('Simulated Render PUT /env-vars failure')
            # Critically: PUT /env-vars updates ONLY configured_env, NEVER live_container_env!
            self.configured_env = {item['key']: item['value'] for item in data}
            self._record('render_put_env', {'keys': sorted(self.configured_env)})
            return []
        if path == f'/services/{self.service_id}/suspend' and method == 'POST':
            if self.fail_on_suspend:
                raise ValueError('Simulated Render POST /suspend outage')
            self.suspended = 'suspended'
            self._record('render_suspend')
            return {}
        if path == f'/services/{self.service_id}/resume' and method == 'POST':
            # Critically: POST /resume resurrects the PREVIOUS live deployment (image + env)!
            self.suspended = 'not_suspended'
            live = next((d for d in self.deploys if d['status'] == 'live'), None)
            if live is not None:
                self.live_container_image = live['image']['ref']
                self.live_container_env = dict(live['env'])
            self._record('render_resume', {'resurrected_deploy': live['id'] if live else None})
            return {}
        if path.startswith(f'/services/{self.service_id}/deploys?'):
            return [{'deploy': {k: v for k, v in d.items() if k != 'env'}} for d in self.deploys]
        if path == f'/services/{self.service_id}/deploys' and data is not None:
            if self.fail_on_deploy_post == 'error_before_create':
                raise ValueError('Simulated Render POST /deploys network timeout before creation')
            self.deploy_counter += 1
            dep_id = f'dep-sim{self.deploy_counter:03d}'
            ref = data['imageUrl']
            status = self.fail_deploy_status or 'live'
            snap_env = dict(self.configured_env)
            if status == 'live':
                for existing in self.deploys:
                    if existing['status'] == 'live':
                        existing['status'] = 'deactivated'
                self.live_container_image = ref
                self.live_container_env = snap_env
            dep = {'id': dep_id, 'status': status,
                   'image': {'ref': ref, 'sha': ref.split('@')[1]}, 'env': snap_env}
            self.deploys.insert(0, dep)
            self._record('render_deploy_create', {'deploy_id': dep_id, 'status': status})
            if self.fail_on_deploy_post == 'drop_after_create':
                raise ValueError('Simulated lost response after Render created deployment')
            return {k: v for k, v in dep.items() if k != 'env'}
        if path.startswith(f'/services/{self.service_id}/deploys/'):
            dep_id = path.rsplit('/', 1)[-1]
            dep = next(d for d in self.deploys if d['id'] == dep_id)
            return {k: v for k, v in dep.items() if k != 'env'}
        raise AssertionError(f'Unexpected Render API call: {method} {path}')

    def assert_zero_unsafe_unlock_invariant(self, candidate_image, *, start_index=0):
        """Explicitly FAIL if goldtech_runtime was ever enabled while pre-migration image was live
        or before candidate_image was verified live in closed mode (both ready and login 503)."""
        ready_closed_verified = False
        login_closed_verified = False
        for event, state in self.timeline[start_index:]:
            if (event == 'edge_ready_check'
                    and state.get('status') == 'maintenance_bootstrap'
                    and state.get('live_image') == candidate_image
                    and state.get('runtime_can_login') is False
                    and state.get('runtime_has_connect') is False):
                ready_closed_verified = True
            if (event == 'edge_login_check'
                    and state.get('http_status') == 503
                    and state.get('mode') == 'closed'
                    and state.get('live_image') == candidate_image
                    and state.get('runtime_can_login') is False
                    and state.get('runtime_has_connect') is False):
                login_closed_verified = True
            if event == 'db_unlock':
                if state['live_image'] != candidate_image:
                    raise AssertionError(
                        f"F-01 VIOLATION: goldtech_runtime unlocked while live image was {state['live_image']}"
                    )
                if not (ready_closed_verified and login_closed_verified):
                    raise AssertionError(
                        'F-01 VIOLATION: goldtech_runtime unlocked before candidate_image passed both closed /health/ready and /api/v1/auth/login 503'
                    )
            if event == 'render_resume':
                if state['live_image'] != candidate_image and (
                    state['runtime_can_login'] or state['runtime_has_connect']
                ):
                    raise AssertionError(
                        'F-01 VIOLATION: POST /resume resurrected pre-migration image while goldtech_runtime was unlocked'
                    )


def make_stateful_smoke(sim, db, *, fail_closed_ready=False, fail_canary_edge=False,
                        fail_open_edge=False, csp_header=STRICT_CSP,
                        permissions_policy='camera=(), microphone=(), geolocation=()'):
    class _StatefulSmoke:
        def __init__(self, origin):
            self.origin = origin

        def wait_ready(self, *, expected_status=None):
            if sim.suspended != 'not_suspended':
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
                    if sim.suspended == 'not_suspended' else (503, {}, None)
            elif path == '/health/ready':
                mode = sim.live_container_env.get('MaintenanceBarrier__Mode')
                if sim.suspended != 'not_suspended':
                    status, hdrs, body = 503, {}, None
                elif mode == 'closed':
                    if fail_closed_ready:
                        status, hdrs, body = 503, {}, None
                    else:
                        status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'status': 'maintenance_bootstrap'}
                elif db.runtime_can_login and db.runtime_has_connect:
                    status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'status': 'ready'}
                else:
                    status, hdrs, body = 503, {}, None
                sim._record('edge_ready_check', {'http_status': status, 'status': (body or {}).get('status')})
            elif path == '/openapi/v1.json':
                status, hdrs, body = 404, {}, None
            elif path == '/':
                if fail_canary_edge and sim.live_container_env.get('MaintenanceBarrier__Mode') == 'canary':
                    raise ValueError('Simulated canary edge verification failure')
                hdrs = {
                    'Strict-Transport-Security': 'max-age=31536000',
                    'X-Content-Type-Options': 'nosniff',
                    'Referrer-Policy': 'no-referrer',
                    'Cache-Control': 'no-store',
                    'Content-Security-Policy': csp_header,
                }
                if permissions_policy is not None:
                    hdrs['Permissions-Policy'] = permissions_policy
                status, body = 200, None
            elif path == '/api/v1/auth/login':
                mode = sim.live_container_env.get('MaintenanceBarrier__Mode')
                if mode in ('closed', 'canary'):
                    status, hdrs, body = 503, {'Content-Type': 'application/problem+json'}, {
                        'status': 503, 'title': 'Service temporarily unavailable', 'code': 'maintenance_barrier',
                    }
                else:
                    status, hdrs, body = 400, {'Content-Type': 'application/problem+json'}, {
                        'status': 400, 'title': 'Invalid login input', 'code': 'http_400',
                    }
                sim._record('edge_login_check', {'http_status': status, 'mode': mode})
            else:
                status, hdrs, body = 404, {}, None
            if status not in expected:
                raise ValueError(f'Render smoke request returned unexpected HTTP {status}')
            return hdrs, body

        def edge(self):
            if fail_open_edge:
                raise ValueError('Simulated post-release open edge failure')
            self.wait_ready(expected_status='ready')
            headers, _ = self.call('/', {200})
            from infra.cloud.render_release import validate_ingress_headers
            validate_ingress_headers(headers)
            self.call('/api/v1/auth/login', {400}, payload={'username': '', 'password': ''})

    return _StatefulSmoke


def build_release_fixture(root):
    repo = root / 'repo'; repo.mkdir()
    def git(*args):
        return subprocess.run(['git', '-C', str(repo), *args], capture_output=True, text=True, check=True).stdout.strip()
    git('init', '-q')
    git('config', 'user.name', 'Synthetic')
    git('config', 'user.email', 'synthetic@example.invalid')
    mig_dir = repo / 'src/Goldtech.Api/Data/Migrations'
    mig_dir.mkdir(parents=True)
    expected_migs = ['20261101120408_InitialPilot', '20261101204204_VerifiedDiagnosis']
    missing_mig = '20261211003500_PracticalWorkflowAlignment'
    for name in (*expected_migs, missing_mig):
        (mig_dir / f'{name}.cs').write_text('// migration')
    git('add', '.'); git('commit', '-qm', 'reviewed')
    sha = git('rev-parse', 'HEAD')
    state = root / 'state'; state.mkdir(mode=0o700)
    key = root / 'ledger-key'; key.write_bytes(b'k' * 32); key.chmod(0o600)
    ledger = Ledger(state, key)
    host = 'ep-example.test.aws.neon.tech'
    current_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64
    candidate_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64
    recovery_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + '7' * 64
    image_config = 'sha256:' + 'e' * 64
    recovery_config = 'sha256:' + '8' * 64
    img_scan = json.dumps({'SchemaVersion': 2, 'Metadata': {'RepoDigests': [candidate_image]},
                           'Results': [{'Target': 'app', 'Vulnerabilities': [], 'Secrets': []}]}).encode()
    dep_scan = json.dumps({'SchemaVersion': 2, 'Results': [{'Target': 'deps', 'Vulnerabilities': [], 'Secrets': []}]}).encode()
    for name, raw in (('image-scan.json', img_scan), ('dependency-scan.json', dep_scan)):
        p = state / name; p.write_bytes(raw); p.chmod(0o600)
    manifest = {
        'version': 1, 'nonce': '0123456789abcdef' * 4,
        'project': 'project-example-1234', 'branch': 'br-staging-example-1234',
        'parent_branch': 'br-parent-example-1234', 'database': 'goldtech_synthetic',
        'workspace': 'tea-example123', 'service': 'srv-example123', 'current_deploy': 'dep-example123',
        'source_sha': sha, 'reviewed_head': sha, 'reviewed_pr': 139,
        'current_image': current_image, 'candidate_image': candidate_image,
        'image_config_digest': image_config, 'expected_migrations': expected_migs,
        'rehearsal_sha256': '0' * 64,
        'image_scan_sha256': hashlib.sha256(img_scan).hexdigest(),
        'dependency_scan_sha256': hashlib.sha256(dep_scan).hexdigest(),
        'barrier_contract_sha256': '0' * 64, 'recovery_plan_sha256': '0' * 64,
    }
    contract = {
        'version': 1, 'target_sha256': preflight.target_digest(manifest),
        'service_id': manifest['service'], 'database': 'goldtech_synthetic',
        'owner_role': 'goldtech_synthetic_owner', 'runtime_role': 'goldtech_runtime',
        'max_duration_seconds': 1800,
        'canary_accounts': ['sales-01@goldtech.example'],
        'canary_ticket_ids': ['11111111-1111-4111-8111-111111111111'],
        'allowed_canary_operations': ['read_ticket', 'verify_diagnosis'],
        'deny_ordinary_login': True, 'deny_unrelated_writes': True,
        'rbac_csrf_enforced': True, 'fail_closed_on_expiry': True,
    }
    manifest['barrier_contract_sha256'] = barrier.contract_digest(contract)
    recovery_plan = {
        'version': 1, 'target_sha256': preflight.target_digest(manifest),
        'mode': 'compatible-image', 'incompatible_image': current_image,
        'recovery_image': recovery_image, 'recovery_config_digest': recovery_config,
        'forward_fix_sha': None, 'prior_backup_is_zero_loss': False,
        'allow_down_migration': False, 'preserve_migrated_data': True,
        'preserve_post_cutover_records': True, 'schema_compatible': True,
    }
    manifest['recovery_plan_sha256'] = hashlib.sha256(
        release.RECOVERY_PREFIX + canonical(recovery_plan)
    ).hexdigest()
    proof = {
        'lane': 'populated-disposable', 'mode': 'neon-branch',
        'executed_image': candidate_image, 'source_sha': sha,
        'candidate_image': candidate_image, 'image_config_digest': image_config,
        'target_sha256': preflight.target_digest(manifest),
        'expected_migrations_sha256': hashlib.sha256(canonical(expected_migs)).hexdigest(),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'recovery_plan_sha256': manifest['recovery_plan_sha256'],
        'created_at': datetime.now(timezone.utc).isoformat(),
    } | {name: True for name in preflight.REHEARSAL_CHECKS}
    ledger.write('populated-rehearsal', proof)
    manifest['rehearsal_sha256'] = hashlib.sha256((state / 'populated-rehearsal.json').read_bytes()).hexdigest()
    commitment = preflight.validate_manifest(manifest)
    provider = {
        'project': {'id': manifest['project'], 'pg_version': 18},
        'branch': {'id': manifest['branch'], 'parent_id': manifest['parent_branch'],
                   'default': False, 'expires_at': None, 'current_state': 'ready'},
        'database': {'branch_id': manifest['branch'], 'name': 'goldtech_synthetic',
                     'owner_name': 'goldtech_synthetic_owner'},
        'endpoints': [{'type': 'read_write', 'project_id': manifest['project'],
                       'branch_id': manifest['branch'], 'host': host}],
    }
    github_bundle = {
        'gh_token': 'synthetic',
        'pull': {'number': 139, 'state': 'closed', 'merged': True, 'merged_at': '2026-12-12T03:00:00Z',
                 'head': {'sha': sha}, 'merge_commit_sha': sha, 'base': {'ref': 'main'}},
        'reviews': [], 'issue_comments': [], 'inventories_complete': True,
        'schema_approval': {'id': 10, 'issue_url': preflight.ISSUE, 'user': {'login': preflight.OWNER},
                            'author_association': 'OWNER', 'body': '\n'.join(preflight.schema_lines(manifest)),
                            'created_at': '2026-12-12T02:00:00Z', 'updated_at': '2026-12-12T02:00:00Z'},
        'release_approval': {'id': 11, 'issue_url': preflight.ISSUE, 'user': {'login': preflight.OWNER},
                             'author_association': 'OWNER',
                             'body': '\n'.join(preflight.release_lines(manifest, commitment)),
                             'created_at': '2026-12-12T04:00:00Z', 'updated_at': '2026-12-12T04:00:00Z'},
    }
    return {
        'repo': repo, 'ledger': ledger, 'host': host, 'manifest': manifest, 'commitment': commitment,
        'contract': contract, 'recovery_plan': recovery_plan, 'provider': provider,
        'github_bundle': github_bundle, 'expected_migrations': expected_migs,
        'missing_migration': missing_mig, 'image_config': image_config,
    }
