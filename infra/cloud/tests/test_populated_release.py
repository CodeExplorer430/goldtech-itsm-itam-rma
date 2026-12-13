import ast
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import secrets
import subprocess
import tempfile
import unittest

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_release as release
from infra.cloud import populated_restore as restore
from infra.cloud.durable_evidence import Ledger, canonical
from infra.cloud.populated_rehearsal_sql import make_rehearsal_smoke


class FakeRender:
    def __init__(self, manifest, host):
        self.service_id = manifest['service']
        self.origin = 'https://synthetic-example.onrender.com'
        self.suspended = 'not_suspended'
        self.image = manifest['current_image']
        self.deploy_id = manifest['current_deploy']
        self.fail_deploy = False
        self.env = {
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

    def service(self, service_id):
        assert service_id == self.service_id
        return {
            'id': self.service_id, 'ownerId': 'tea-example123', 'type': 'web_service',
            'autoDeploy': 'no', 'suspended': self.suspended, 'imagePath': self.image,
            'serviceDetails': {'plan': 'free', 'runtime': 'image', 'numInstances': 1,
                               'healthCheckPath': '/health/ready', 'url': self.origin},
        }, self.origin

    def environment(self, service_id):
        return dict(self.env)

    def set_environment(self, service_id, settings):
        self.env = dict(settings)

    def current(self, service_id):
        return [{'id': self.deploy_id, 'status': 'live',
                 'image': {'ref': self.image, 'sha': self.image.split('@')[1]}}]

    def set_suspended(self, service_id, flag):
        self.suspended = 'suspended' if flag else 'not_suspended'

    def deploy(self, service_id, image, settings, ledger, phase):
        if self.fail_deploy:
            raise ValueError('Simulated Render deployment failure')
        self.image, self.env, self.suspended = image, dict(settings), 'not_suspended'
        self.deploy_id = {
            'populated-closed': 'dep-closed999', 'populated': 'dep-new999', 'recovery-closed': 'dep-recclosed999',
            'recovery': 'dep-rec999', 'release': 'dep-rel999', 'recovery-release': 'dep-recrel999',
        }.get(phase, 'dep-999')
        return self.deploy_id


class FakeDatabase:
    def __init__(self, expected_migrations):
        self.migrations = list(expected_migrations)
        self.runtime_can_login = True
        self.runtime_has_connect = True
        self.public_has_connect = False
        self.non_operator_sessions = 0
        self.extra_cols = False
        self.mutate_row = False

    def exec_sql(self, query):
        if 'ALTER ROLE goldtech_runtime NOLOGIN' in query:
            self.runtime_can_login = self.runtime_has_connect = self.public_has_connect = False
            return ''
        if 'ALTER ROLE goldtech_runtime LOGIN' in query:
            self.runtime_can_login = self.runtime_has_connect = True
            self.public_has_connect = False
            return ''
        if 'runtime_can_login' in query:
            return json.dumps({
                'runtime_can_login': self.runtime_can_login, 'runtime_has_connect': self.runtime_has_connect,
                'public_has_connect': self.public_has_connect, 'non_operator_sessions': self.non_operator_sessions,
                'prepared_xacts': 0, 'unexpected_login_connectors': 0,
            })
        if 'pg_attribute' in query:
            return json.dumps([
                {'name': t, 'owner': restore.OWNER,
                 'columns': ['Id', 'Name'] + (['Department'] if self.extra_cols and t == 'Tickets' else [])}
                for t in restore.REQUIRED_TABLES
            ])
        if 'row_count' in query:
            digest = ('9' * 64) if (self.mutate_row and '"Tickets"' in query) else ('2' * 64)
            return json.dumps({'row_count': 10, 'sha256': digest})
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
                'database_owner_ok': True, 'objects_owned_by_owner': True, 'runtime_attributes_ok': True,
                'runtime_not_privileged_member': True, 'public_schema_hardened': True,
                'migrations_history_readonly': True, 'audit_tables_append_only': True, 'operations_schema_hardened': True,
            })
        return json.dumps([{'name': 'Tickets', 'owner': restore.OWNER}])


class PopulatedReleaseTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.repo = self.root / 'repo'; self.repo.mkdir()
        self._init_git_repo()
        self.state = self.root / 'state'; self.state.mkdir(mode=0o700)
        self.key = self.root / 'ledger-key'; self.key.write_bytes(b'k' * 32); self.key.chmod(0o600)
        self.ledger = Ledger(self.state, self.key)
        self.expected_migrations = [
            '20261101120408_InitialPilot',
            '20261101204204_VerifiedDiagnosis',
        ]
        self.missing_migration = '20261211003500_PracticalWorkflowAlignment'
        self.host = 'ep-example.test.aws.neon.tech'
        self.candidate_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64
        self.current_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64
        self.recovery_image = 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + '7' * 64
        self.image_config = 'sha256:' + 'e' * 64
        self.recovery_config = 'sha256:' + '8' * 64
        self._write_scans()
        self.manifest = {
            'version': 1, 'nonce': '0123456789abcdef' * 4,
            'project': 'project-example-1234', 'branch': 'br-staging-example-1234',
            'parent_branch': 'br-parent-example-1234', 'database': 'goldtech_synthetic',
            'workspace': 'tea-example123', 'service': 'srv-example123', 'current_deploy': 'dep-example123',
            'source_sha': self.source_sha, 'reviewed_head': self.reviewed_head, 'reviewed_pr': 139,
            'current_image': self.current_image, 'candidate_image': self.candidate_image,
            'image_config_digest': self.image_config, 'expected_migrations': self.expected_migrations,
            'rehearsal_sha256': '0' * 64, 'image_scan_sha256': self.image_scan_sha,
            'dependency_scan_sha256': self.dep_scan_sha, 'barrier_contract_sha256': '0' * 64,
            'recovery_plan_sha256': '0' * 64,
        }
        self.contract = {
            'version': 1, 'target_sha256': preflight.target_digest(self.manifest),
            'service_id': self.manifest['service'], 'database': 'goldtech_synthetic',
            'owner_role': 'goldtech_synthetic_owner', 'runtime_role': 'goldtech_runtime',
            'max_duration_seconds': 1800,
            'canary_accounts': ['sales-01@goldtech.example'],
            'canary_ticket_ids': ['11111111-1111-4111-8111-111111111111'],
            'allowed_canary_operations': ['read_ticket', 'verify_diagnosis'],
            'deny_ordinary_login': True, 'deny_unrelated_writes': True,
            'rbac_csrf_enforced': True, 'fail_closed_on_expiry': True,
        }
        self.manifest['barrier_contract_sha256'] = barrier.contract_digest(self.contract)
        self.recovery_plan = {
            'version': 1, 'target_sha256': preflight.target_digest(self.manifest),
            'mode': 'compatible-image', 'incompatible_image': self.current_image,
            'recovery_image': self.recovery_image, 'recovery_config_digest': self.recovery_config,
            'forward_fix_sha': None, 'prior_backup_is_zero_loss': False,
            'allow_down_migration': False, 'preserve_migrated_data': True,
            'preserve_post_cutover_records': True, 'schema_compatible': True,
        }
        self.manifest['recovery_plan_sha256'] = hashlib.sha256(
            release.RECOVERY_PREFIX + canonical(self.recovery_plan)
        ).hexdigest()
        self._write_rehearsal()
        self.commitment = preflight.validate_manifest(self.manifest)
        self.render = FakeRender(self.manifest, self.host)
        self.db = FakeDatabase(self.expected_migrations)
        self.provider = {
            'project': {'id': self.manifest['project'], 'pg_version': 18},
            'branch': {'id': self.manifest['branch'], 'parent_id': self.manifest['parent_branch'],
                       'default': False, 'expires_at': None, 'current_state': 'ready'},
            'database': {'branch_id': self.manifest['branch'], 'name': 'goldtech_synthetic',
                         'owner_name': 'goldtech_synthetic_owner'},
            'endpoints': [{'type': 'read_write', 'project_id': self.manifest['project'],
                           'branch_id': self.manifest['branch'], 'host': self.host}],
        }

    def _init_git_repo(self):
        def git(*args):
            return subprocess.run(['git', '-C', str(self.repo), *args], capture_output=True, text=True, check=True).stdout.strip()
        git('init', '-q')
        git('config', 'user.name', 'Synthetic')
        git('config', 'user.email', 'synthetic@example.invalid')
        mig_dir = self.repo / 'src/Goldtech.Api/Data/Migrations'
        mig_dir.mkdir(parents=True)
        for name in ('20261101120408_InitialPilot', '20261101204204_VerifiedDiagnosis', '20261211003500_PracticalWorkflowAlignment'):
            (mig_dir / f'{name}.cs').write_text('// migration')
        git('add', '.'); git('commit', '-qm', 'reviewed')
        self.reviewed_head = git('rev-parse', 'HEAD')
        self.source_sha = self.reviewed_head

    def _write_scans(self):
        img_scan = json.dumps({'SchemaVersion': 2, 'Metadata': {'RepoDigests': [self.candidate_image]},
                               'Results': [{'Target': 'app', 'Vulnerabilities': [], 'Secrets': []}]}).encode()
        dep_scan = json.dumps({'SchemaVersion': 2, 'Results': [{'Target': 'deps', 'Vulnerabilities': [], 'Secrets': []}]}).encode()
        for name, data in (('image-scan.json', img_scan), ('dependency-scan.json', dep_scan)):
            path = self.state / name; path.write_bytes(data); path.chmod(0o600)
        self.image_scan_sha = hashlib.sha256(img_scan).hexdigest()
        self.dep_scan_sha = hashlib.sha256(dep_scan).hexdigest()

    def _write_rehearsal(self):
        proof = {
            'lane': 'populated-disposable', 'mode': 'neon-branch',
            'executed_image': self.candidate_image, 'source_sha': self.source_sha,
            'candidate_image': self.candidate_image, 'image_config_digest': self.image_config,
            'target_sha256': preflight.target_digest(self.manifest),
            'expected_migrations_sha256': hashlib.sha256(canonical(self.expected_migrations)).hexdigest(),
            'barrier_contract_sha256': self.manifest['barrier_contract_sha256'],
            'recovery_plan_sha256': self.manifest['recovery_plan_sha256'],
            'created_at': datetime.now(timezone.utc).isoformat(),
        } | {name: True for name in preflight.REHEARSAL_CHECKS}
        self.ledger.write('populated-rehearsal', proof)
        self.manifest['rehearsal_sha256'] = hashlib.sha256(
            (self.state / 'populated-rehearsal.json').read_bytes()
        ).hexdigest()

    def _github_bundle(self):
        return {
            'gh_token': 'synthetic',
            'pull': {'number': 139, 'state': 'closed', 'merged': True, 'merged_at': '2026-12-12T03:00:00Z',
                     'head': {'sha': self.reviewed_head}, 'merge_commit_sha': self.reviewed_head,
                     'base': {'ref': 'main'}},
            'reviews': [],
            'issue_comments': [],
            'inventories_complete': True,
            'schema_approval': {'id': 10, 'issue_url': preflight.ISSUE, 'user': {'login': preflight.OWNER},
                                'author_association': 'OWNER',
                                'body': '\n'.join(preflight.schema_lines(self.manifest)),
                                'created_at': '2026-12-12T02:00:00Z', 'updated_at': '2026-12-12T02:00:00Z'},
            'release_approval': {'id': 11, 'issue_url': preflight.ISSUE, 'user': {'login': preflight.OWNER},
                                 'author_association': 'OWNER',
                                 'body': '\n'.join(preflight.release_lines(self.manifest, self.commitment)),
                                 'created_at': '2026-12-12T04:00:00Z', 'updated_at': '2026-12-12T04:00:00Z'},
        }

    def _run_preflight_and_backup(self):
        svc, _ = self.render.service(self.manifest['service'])
        render_inv = {
            'service': svc, 'environment': self.render.environment(self.manifest['service']),
            'deployments': self.render.current(self.manifest['service']),
            'inventory': {'deployments_complete': True, 'domains_complete': True, 'domains': [],
                          'environment_groups_complete': True, 'linked_environment_groups': [],
                          'secret_files_complete': True, 'secret_files': []},
        }
        pf = release.cmd_preflight(
            self.ledger, self.manifest, self.commitment, self.contract, self.recovery_plan,
            provider=self.provider, render_inventory=render_inv, github_bundle=self._github_bundle(),
            exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host}, root=self.repo,
            image_verifier=lambda img, sha: self.image_config, main_verifier=lambda sha, tok: None,
        )
        self.assertEqual([self.missing_migration], pf['missing_migrations'])
        bk = release.cmd_backup(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host}, provider=self.provider,
            archive_path=self.root / 'pre.dump.gpg', key_path=self.root / 'rec.key',
            capturer=lambda *a, **k: 'f' * 64,
            restore_verifier=lambda *a, **k: {'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True},
        )
        self.assertTrue(bk['restore_verified'])
        self.assertEqual('suspended', self.render.suspended)
        self.assertFalse(self.db.runtime_can_login)

    def test_full_incremental_release_lifecycle_never_calls_assert_empty(self):
        tree = ast.parse(Path(release.__file__).read_text())
        names = {
            node.id for node in ast.walk(tree) if isinstance(node, ast.Name)
        } | {
            node.attr for node in ast.walk(tree) if isinstance(node, ast.Attribute)
        }
        self.assertNotIn('assert_empty', names)
        self.assertNotIn('durable_database', names)
        self._run_preflight_and_backup()

        def apply_missing(image, env):
            self.db.migrations.append(self.missing_migration)
            self.db.extra_cols = True

        mg = release.cmd_migrate(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
            root=self.repo, migrate_runner=apply_missing,
        )
        self.assertEqual([self.missing_migration], mg['applied_migrations'])
        self.assertEqual('suspended', self.render.suspended)

        ok_smoke = make_rehearsal_smoke(self.render)
        dp = release.cmd_deploy(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
            smoke_factory=ok_smoke,
        )
        self.assertEqual('dep-new999', dp['deploy_id'])
        self.assertEqual('dep-closed999', dp['closed_deploy_id'])
        self.assertEqual('canary', self.ledger.read('barrier')['state'])
        self.assertEqual('canary', self.render.env['MaintenanceBarrier__Mode'])

        vf = release.cmd_verify(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host}, smoke_factory=ok_smoke,
        )
        self.assertTrue(vf['acceptance_passed'])
        # Barrier is still in canary until explicit complete
        self.assertEqual('canary', self.ledger.read('barrier')['state'])

        done = release.cmd_complete(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host}, smoke_factory=ok_smoke,
        )
        self.assertEqual('released', done['barrier_state'])
        self.assertEqual('dep-rel999', done['deploy_id'])
        self.assertTrue(done['post_release_edge_verified'])
        self.assertEqual('not_suspended', self.render.suspended)
        self.assertNotIn('MaintenanceBarrier__Mode', self.render.env)

    def test_fault_injections_hold_or_reengage_barrier(self):
        self._run_preflight_and_backup()

        # C1: wrong PGHOST fails closed before running SQL or migrate
        with self.assertRaises(ValueError):
            release.cmd_migrate(
                self.ledger, self.manifest, self.commitment, self.contract,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': 'ep-wrong.test.aws.neon.tech'},
                root=self.repo, migrate_runner=lambda i, e: None,
            )

        # 1. Migration failure keeps barrier engaged
        def fail_mig(image, env):
            raise ValueError('Migration SQL failed')

        with self.assertRaises(ValueError):
            release.cmd_migrate(
                self.ledger, self.manifest, self.commitment, self.contract,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
                root=self.repo, migrate_runner=fail_mig,
            )
        self.assertEqual('engaged', self.ledger.read('barrier')['state'])
        self.assertEqual('suspended', self.render.suspended)

        # Now succeed migration
        def ok_mig(image, env):
            self.db.migrations.append(self.missing_migration)
            self.db.extra_cols = True

        release.cmd_migrate(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
            root=self.repo, migrate_runner=ok_mig,
        )

        # 2. Deployment failure re-engages barrier
        ok_smoke = make_rehearsal_smoke(self.render)
        self.render.fail_deploy = True
        with self.assertRaises(ValueError):
            release.cmd_deploy(
                self.ledger, self.manifest, self.commitment, self.contract,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
                smoke_factory=ok_smoke,
            )
        self.assertEqual('engaged', self.ledger.read('barrier')['state'])
        self.assertEqual('suspended', self.render.suspended)
        self.assertFalse(self.db.runtime_can_login)

        # Now succeed deploy
        self.render.fail_deploy = False
        release.cmd_deploy(
            self.ledger, self.manifest, self.commitment, self.contract,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
            smoke_factory=ok_smoke,
        )

        # 3. Acceptance failure re-engages barrier and blocks complete
        class FailingSmoke:
            def __init__(self, origin): pass
            def wait_ready(self, **kwargs): raise ValueError('Readiness probe 503')

        with self.assertRaises(ValueError):
            release.cmd_verify(
                self.ledger, self.manifest, self.commitment, self.contract,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
                smoke_factory=FailingSmoke,
            )
        self.assertEqual('engaged', self.ledger.read('barrier')['state'])
        self.assertEqual('suspended', self.render.suspended)
        with self.assertRaises(ValueError):
            release.cmd_complete(
                self.ledger, self.manifest, self.commitment, self.contract,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
                smoke_factory=make_rehearsal_smoke(self.render),
            )

    def test_recovery_requires_preflight_rejects_old_image_and_supports_compatible_recovery(self):
        ok_smoke = make_rehearsal_smoke(self.render)

        # H3: recovery without preflight checkpoint fails closed
        with self.assertRaises(ValueError):
            release.cmd_recover(
                self.ledger, self.manifest, self.commitment, self.contract, self.recovery_plan,
                render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
                image_verifier=lambda img, sha: self.recovery_config, smoke_factory=ok_smoke,
            )

        self._run_preflight_and_backup()
        for bad in (
            {'recovery_image': self.current_image},
            {'allow_down_migration': True},
            {'prior_backup_is_zero_loss': True},
            {'preserve_post_cutover_records': False},
            {'schema_compatible': False},
        ):
            bad_plan = self.recovery_plan | bad
            bad_manifest = self.manifest | {
                'recovery_plan_sha256': hashlib.sha256(release.RECOVERY_PREFIX + canonical(bad_plan)).hexdigest(),
            }
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                release.validate_recovery_plan(bad_plan, bad_manifest)

        rec = release.cmd_recover(
            self.ledger, self.manifest, self.commitment, self.contract, self.recovery_plan,
            render=self.render, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.host},
            image_verifier=lambda img, sha: self.recovery_config,
            smoke_factory=ok_smoke,
        )
        self.assertTrue(rec['recovery_verified'])
        self.assertFalse(rec['prior_backup_is_zero_loss'])
        self.assertFalse(rec['used_down_migration'])
        self.assertTrue(rec['preserves_post_cutover_records'])
        self.assertEqual('released', self.ledger.read('barrier')['state'])
        self.assertNotIn('MaintenanceBarrier__Mode', self.render.env)

    def test_render_deploy_pagination_and_trivy_list_type_validation(self):
        class PaginatedRender:
            def __init__(self): self.calls = []
            def api(self, path):
                self.calls.append(path)
                if 'cursor=' not in path:
                    return [{'deploy': {'id': f'dep-{i:03d}', 'status': 'deactivated'}, 'cursor': f'cur-{i}'} for i in range(20)]
                return [{'deploy': {'id': 'dep-020', 'status': 'live'}, 'cursor': 'cur-20'}]

        pr = PaginatedRender()
        deploys, complete = release.load_render_deploys(pr, 'srv-example123')
        self.assertTrue(complete)
        self.assertEqual(21, len(deploys))
        self.assertEqual(2, len(pr.calls))

        bad_scan = self.state / 'bad-scan.json'
        raw = json.dumps({'SchemaVersion': 2, 'Results': [{'Target': 'app', 'Secrets': 'not-a-list'}]}).encode()
        bad_scan.write_bytes(raw); bad_scan.chmod(0o600)
        with self.assertRaises(ValueError):
            release.validate_scan_file(bad_scan, hashlib.sha256(raw).hexdigest())

    def test_deploy_under_barrier_patches_nested_image_and_optional_credential(self):
        from infra.cloud.tests._stateful_render_sim import StatefulRenderSimulator, TrackedDatabase

        for idx, (cred, expected_img) in enumerate((
            ({'id': 'rgc-example123'}, {'imagePath': self.candidate_image, 'registryCredentialId': 'rgc-example123'}),
            (None, {'imagePath': self.candidate_image}),
        )):
            timeline, patches = [], []
            sim = StatefulRenderSimulator(self.manifest, self.host, TrackedDatabase(self.expected_migrations, timeline), timeline)
            sim.suspended = 'suspended'
            orig_api = sim.api
            def wrapped_api(path, data=None, method=None, _o=orig_api, _c=cred, _p=patches):
                if path == f"/services/{self.manifest['service']}" and method is None:
                    svc = _o(path, data, method)
                    svc.pop('registryCredential', None) if _c is None else svc.__setitem__('registryCredential', _c)
                    return svc
                if method == 'PATCH':
                    _p.append((path, data))
                return _o(path, data, method)
            sim.api = wrapped_api
            dep_id = sim.deploy(
                self.manifest['service'], self.candidate_image,
                sim.configured_env | barrier.barrier_env_vars(self.contract, 'closed', '2026-12-12T07:00:00+00:00'),
                self.ledger, f'patchtest-{idx}',
            )
            self.assertTrue(dep_id.startswith('dep-sim'))
            self.assertEqual([(f"/services/{self.manifest['service']}", {'image': expected_img})], patches)


if __name__ == '__main__':
    unittest.main()
