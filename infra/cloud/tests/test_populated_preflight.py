import hashlib
import json
import subprocess
import sys
import tempfile
import unittest
from datetime import datetime, timezone
from pathlib import Path

from infra.cloud import populated_preflight as gate
from infra.cloud.durable_evidence import Ledger, canonical


class PopulatedPreflight(unittest.TestCase):
    def setUp(self):
        self.manifest = {
            'version': 1,
            'nonce': '0123456789abcdef' * 4,
            'project': 'project-example-1234',
            'branch': 'br-staging-example-1234',
            'parent_branch': 'br-parent-example-1234',
            'database': 'goldtech_synthetic',
            'workspace': 'tea-example123',
            'service': 'srv-example123',
            'current_deploy': 'dep-example123',
            'source_sha': 'a' * 40,
            'reviewed_head': 'b' * 40,
            'reviewed_pr': 139,
            'current_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64,
            'candidate_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64,
            'image_config_digest': 'sha256:' + 'e' * 64,
            'expected_migrations': ['20261101000000_Initial', '20261102000000_Assets'],
            'rehearsal_sha256': 'f' * 64,
            'image_scan_sha256': '1' * 64,
            'dependency_scan_sha256': '2' * 64,
            'barrier_contract_sha256': '3' * 64,
            'recovery_plan_sha256': '4' * 64,
        }
        self.commitment = gate.validate_manifest(self.manifest)

    def comment(self, lines):
        return {'id': 123, 'issue_url': gate.ISSUE, 'user': {'login': gate.OWNER},
                'author_association': 'OWNER', 'body': '\n'.join(lines),
                'created_at': '2026-12-12T02:00:00Z', 'updated_at': '2026-12-12T02:00:00Z'}

    def test_entire_salted_bundle_is_committed(self):
        expected = hashlib.sha256(b'goldtech-populated-release-v1\0' + canonical(self.manifest)).hexdigest()
        self.assertEqual(expected, self.commitment)
        self.assertNotEqual(gate.target_digest(self.manifest),
                            gate.target_digest(self.manifest | {'nonce': 'abcdef0123456789' * 4}))
        for field, value in [('nonce', 'abcdef0123456789' * 4), ('branch', 'br-other-example-1234'),
                             ('current_deploy', 'dep-other123'), ('recovery_plan_sha256', '5' * 64)]:
            with self.subTest(field=field):
                self.assertNotEqual(self.commitment, gate.validate_manifest(self.manifest | {field: value}))
        for field, value in [('project', '../other'), ('branch', 'production'), ('database', 'postgres'),
                             ('source_sha', 'main'), ('candidate_image', self.manifest['candidate_image'] + ':latest'),
                             ('expected_migrations', ['20261102000000_Assets', '20261101000000_Initial'])]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.validate_manifest(self.manifest | {field: value})
        with self.assertRaises(ValueError): gate.validate_manifest(self.manifest | {'unknown': True})

    def test_manifest_must_be_private_and_reject_duplicate_fields(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'manifest.json'
            path.write_text(json.dumps(self.manifest)); path.chmod(0o600)
            loaded, commitment = gate.read_manifest(path)
            self.assertEqual(self.manifest, loaded)
            self.assertEqual(self.commitment, commitment)
            path.chmod(0o644)
            with self.assertRaises(ValueError): gate.read_manifest(path)
            path.chmod(0o600); path.write_text('{"project":"a","project":"b"}')
            with self.assertRaises(ValueError): gate.read_manifest(path)

    def test_manifest_cannot_be_opened_through_untrusted_aliases(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp); real = root / 'real'; real.mkdir(mode=0o700)
            nested = real / 'nested'; nested.mkdir(mode=0o700)
            path = nested / 'manifest.json'; path.write_text(json.dumps(self.manifest)); path.chmod(0o600)
            alias = root / 'alias'; alias.symlink_to(real, target_is_directory=True)
            with self.assertRaises((ValueError, OSError)): gate.read_manifest(alias / 'nested' / path.name)
            hardlink = root / 'hardlink.json'; hardlink.hardlink_to(path)
            with self.assertRaises(ValueError): gate.read_manifest(path)

    def test_commitment_command_does_not_disclose_target_or_authorize_release(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'manifest.json'
            path.write_text(json.dumps(self.manifest)); path.chmod(0o600)
            result = subprocess.run([sys.executable, '-m', 'infra.cloud.populated_preflight',
                                     '--manifest', str(path)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode)
            self.assertEqual({'release_commitment': self.commitment, 'authorized': False,
                              'scope': 'manifest_only'}, json.loads(result.stdout))
            self.assertNotIn(self.manifest['project'], result.stdout + result.stderr)
            path.chmod(0o644)
            result = subprocess.run([sys.executable, '-m', 'infra.cloud.populated_preflight',
                                     '--manifest', str(path)], capture_output=True, text=True)
            self.assertNotEqual(0, result.returncode)
            self.assertNotIn(self.manifest['project'], result.stdout + result.stderr)

    def test_owner_release_attestation_binds_complete_bundle(self):
        approval = self.comment(gate.release_lines(self.manifest, self.commitment))
        gate.validate_release_approval(approval, self.manifest, self.commitment, [], True)
        for changed in [approval | {'issue_url': gate.ISSUE + '0'},
                        approval | {'user': {'login': 'someone-else'}},
                        approval | {'author_association': 'MEMBER'},
                        approval | {'updated_at': '2026-12-12T02:10:00Z'},
                        approval | {'body': approval['body'] + '\nI revoke this approval'},
                        approval | {'body': approval['body'].replace(self.commitment, '0' * 64)}]:
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                gate.validate_release_approval(changed, self.manifest, self.commitment, [], True)
        for field, value in [('current_deploy', 'dep-other123'), ('branch', 'br-other-example-1234'),
                             ('recovery_plan_sha256', '5' * 64), ('image_config_digest', 'sha256:' + '6' * 64)]:
            changed = self.manifest | {field: value}
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.validate_release_approval(approval, changed, gate.validate_manifest(changed), [], True)
        later = self.comment(['I withdraw my earlier approval']) | {'id': 124, 'created_at': '2026-12-12T02:01:00Z'}
        with self.assertRaises(ValueError): gate.validate_release_approval(approval, self.manifest, self.commitment, [later], True)
        earlier_edited = self.comment(['I withdraw']) | {'id': 122, 'created_at': '2026-12-12T01:00:00Z',
                                                        'updated_at': '2026-12-12T02:01:00Z'}
        with self.assertRaises(ValueError): gate.validate_release_approval(approval, self.manifest, self.commitment, [earlier_edited], True)
        with self.assertRaises(ValueError): gate.validate_release_approval(approval, self.manifest, self.commitment, [], False)

    def test_schema_review_must_be_approved_before_merge_at_exact_head(self):
        pull = {'number': 139, 'state': 'closed', 'merged': True,
                'merged_at': '2026-12-12T03:00:00Z', 'head': {'sha': self.manifest['reviewed_head']},
                'merge_commit_sha': '9' * 40, 'base': {'ref': 'main'}}
        approval = self.comment(gate.schema_lines(self.manifest))
        gate.validate_schema_review(pull, [], approval, [], True, self.manifest)
        for changed in (approval | {'issue_url': gate.ISSUE + '0'},
                        approval | {'user': {'login': 'someone-else'}}, approval | {'body': ''},
                        approval | {'body': approval['body'].replace(self.manifest['reviewed_head'], '0' * 40)},
                        approval | {'updated_at': '2026-12-12T02:30:00Z'},
                        approval | {'created_at': '2026-12-12T04:00:00Z', 'updated_at': '2026-12-12T04:00:00Z'},
                        approval | {'body': approval['body'] + '\nI withdraw approval'}):
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                gate.validate_schema_review(pull, [], changed, [], True, self.manifest)
        with self.assertRaises(ValueError): gate.validate_schema_review(pull | {'merged': False}, [], approval, [], True, self.manifest)
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [], approval, [], False, self.manifest)
        later = self.comment(['I withdraw approval']) | {'id': 124, 'created_at': '2026-12-12T02:30:00Z',
                                                        'updated_at': '2026-12-12T02:30:00Z'}
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [], approval, [later], True, self.manifest)
        requested = {'id': 2, 'state': 'CHANGES_REQUESTED', 'submitted_at': '2026-12-12T02:30:00Z', 'user': {'login': 'reviewer'}}
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [requested], approval, [], True, self.manifest)
        accepted = requested | {'id': 1, 'state': 'APPROVED'}
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [accepted, requested], approval, [], True, self.manifest)
        gate.validate_schema_review(pull, [requested, accepted | {'id': 3}], approval, [], True, self.manifest)
        comment = requested | {'id': 3, 'state': 'COMMENTED', 'submitted_at': '2026-12-12T04:00:00Z'}
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [requested, comment], approval, [], True, self.manifest)
        owner_comment = comment | {'user': {'login': gate.OWNER}}
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [owner_comment], approval, [], True, self.manifest)
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [accepted, requested | {'id': 1}], approval, [], True, self.manifest)
        with self.assertRaises(ValueError): gate.validate_schema_review(pull, [requested | {'state': 'UNEXPECTED'}], approval, [], True, self.manifest)

    def test_rehearsal_metadata_requires_exact_image_and_complete_recovery(self):
        proof = {'lane': 'populated-disposable', 'mode': 'neon-branch',
                 'executed_image': self.manifest['candidate_image'],
                 'source_sha': self.manifest['source_sha'],
                 'candidate_image': self.manifest['candidate_image'],
                 'image_config_digest': self.manifest['image_config_digest'],
                 'target_sha256': gate.target_digest(self.manifest),
                 'expected_migrations_sha256': hashlib.sha256(canonical(self.manifest['expected_migrations'])).hexdigest(),
                 'barrier_contract_sha256': self.manifest['barrier_contract_sha256'],
                 'recovery_plan_sha256': self.manifest['recovery_plan_sha256'],
                 'created_at': datetime.now(timezone.utc).isoformat()}
        proof.update({name: True for name in gate.REHEARSAL_CHECKS})
        gate.validate_rehearsal_claims(proof, self.manifest, self.commitment, require_neon_mode=True)
        local_proof = proof | {'mode': 'local-pg18', 'executed_image': 'local-pg18-sql'}
        gate.validate_rehearsal_claims(local_proof, self.manifest, self.commitment, require_neon_mode=False)
        with self.assertRaises(ValueError):
            gate.validate_rehearsal_claims(local_proof, self.manifest, self.commitment, require_neon_mode=True)
        for field in ('source_sha', 'candidate_image', 'image_config_digest', 'target_sha256', 'expected_migrations_sha256', 'barrier_contract_sha256', 'recovery_plan_sha256', *gate.REHEARSAL_CHECKS):
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.validate_rehearsal_claims(proof | {field: False}, self.manifest, self.commitment)
        with self.assertRaises(ValueError): gate.validate_rehearsal_claims(proof | {'created_at': '2020-01-01T00:00:00Z'}, self.manifest, self.commitment)

    def test_rehearsal_envelope_must_match_approved_bytes_and_authentication(self):
        proof = {'lane': 'populated-disposable', 'mode': 'neon-branch',
                 'executed_image': self.manifest['candidate_image'],
                 'source_sha': self.manifest['source_sha'],
                 'candidate_image': self.manifest['candidate_image'],
                 'image_config_digest': self.manifest['image_config_digest'],
                 'target_sha256': gate.target_digest(self.manifest),
                 'expected_migrations_sha256': hashlib.sha256(canonical(self.manifest['expected_migrations'])).hexdigest(),
                 'barrier_contract_sha256': self.manifest['barrier_contract_sha256'],
                 'recovery_plan_sha256': self.manifest['recovery_plan_sha256'],
                 'created_at': datetime.now(timezone.utc).isoformat()}
        proof.update({name: True for name in gate.REHEARSAL_CHECKS})
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp); directory = root / 'rehearsal'; directory.mkdir(mode=0o700)
            key = root / 'key'; key.write_bytes(b'k' * 32); key.chmod(0o600)
            ledger = Ledger(directory, key); ledger.write('populated-rehearsal', proof)
            artifact = directory / 'populated-rehearsal.json'
            manifest = self.manifest | {'rehearsal_sha256': hashlib.sha256(artifact.read_bytes()).hexdigest()}
            gate.verify_rehearsal_envelope(ledger, manifest)
            with self.assertRaises(ValueError): gate.verify_rehearsal_envelope(ledger, manifest | {'rehearsal_sha256': '0' * 64})
            bad = json.loads(artifact.read_text()); bad['record']['source_sha'] = '0' * 40
            artifact.write_text(json.dumps(bad)); artifact.chmod(0o600)
            tampered = manifest | {'rehearsal_sha256': hashlib.sha256(artifact.read_bytes()).hexdigest()}
            with self.assertRaises(ValueError): gate.verify_rehearsal_envelope(ledger, tampered)

    def test_runtime_connection_requires_exact_target_and_verified_tls(self):
        expected_host = 'ep-example.synthetic.invalid'
        connection = 'Host=ep-example.synthetic.invalid;Database=goldtech_synthetic;Username=goldtech_runtime;Password=example;SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable'
        gate.validate_runtime_connection(connection, expected_host, self.manifest['database'])
        for changed in (connection.replace(expected_host, 'ep-other.synthetic.invalid'),
                        connection.replace('goldtech_runtime', 'goldtech_owner'),
                        connection.replace('VerifyFull', 'Require'),
                        connection.replace('Channel Binding=Require', 'Channel Binding=Disable'),
                        connection.replace('GSS Encryption Mode=Disable', 'GSS Encryption Mode=Prefer'),
                        connection + ';Host=ep-other.synthetic.invalid',
                        connection + ';Initial Catalog=other',
                        connection + ';Port=5433',
                        connection + ';Search Path=shadow',
                        connection + ';Include Error Detail=true',
                        'Password="x;' + connection.replace('Password=example;', '') + ';ignored="',
                        connection + ';Trust Server Certificate=true'):
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                gate.validate_runtime_connection(changed, expected_host, self.manifest['database'])

    def test_reviewed_backend_and_merge_commit_must_reach_current_source(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            def git(*args):
                return subprocess.run(['git', '-C', str(root), *args], capture_output=True, text=True, check=True).stdout.strip()
            git('init', '-q'); git('config', 'user.name', 'Synthetic Reviewer'); git('config', 'user.email', 'reviewer@example.invalid')
            api = root / 'src/Goldtech.Api'; api.mkdir(parents=True)
            (api / 'test.txt').write_text('reviewed')
            git('add', '.'); git('commit', '-qm', 'reviewed')
            reviewed = git('rev-parse', 'HEAD')
            # Narrow non-runtime documentation allowlist passes cleanly
            (root / 'README.md').write_text('docs only')
            (root / 'docs/security').mkdir(parents=True)
            (root / 'docs/security/audit-2026-12-12.md').write_text('audit notes')
            (root / 'docs/security/remediation-2026-12-13.md').write_text('remediation notes')
            (root / 'docs/security/post-remediation-audit.md').write_text('post audit')
            git('add', '.'); git('commit', '-qm', 'docs only')
            docs_only = git('rev-parse', 'HEAD')
            gate.verify_reviewed_source(root, reviewed, reviewed, docs_only)
            with self.assertRaises(ValueError):
                gate.verify_reviewed_source(root, reviewed, '0' * 40, docs_only)
            # Every release-affecting file category MUST invalidate stale approval (F-10)
            release_paths = (
                'src/Goldtech.Api/Ai/EditPolicy.cs',
                'src/Goldtech.Api/test.txt',
                'Directory.Build.props',
                'global.json',
                'packages.lock.json',
                'infra/cloud/Dockerfile.render',
                'infra/cloud/start-render.sh',
                'infra/staging/Dockerfile.api',
                'apps/web/src/App.tsx',
                '.github/workflows/dotnet.yml',
                'infra/cloud/populated_release.py',
                'docs/ai/qualification-record.json',
                'docs/api/openapi-v1.json',
            )
            for rel_path in release_paths:
                with self.subTest(rel_path=rel_path):
                    git('checkout', '-q', docs_only)
                    target = root / rel_path
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_text('modified-' + rel_path)
                    git('add', '.'); git('commit', '-qm', 'change ' + rel_path)
                    with self.assertRaisesRegex(ValueError, 'release-affecting'):
                        gate.verify_reviewed_source(root, reviewed, reviewed, git('rev-parse', 'HEAD'))

    def test_migration_history_and_operator_confirmation_fail_closed(self):
        gate.validate_history(self.manifest['expected_migrations'], self.manifest)
        for history in ([], self.manifest['expected_migrations'][:-1], self.manifest['expected_migrations'] + ['20261201000000_Unexpected']):
            with self.subTest(history=history), self.assertRaises(ValueError): gate.validate_history(history, self.manifest)
        gate.confirm_release(self.commitment, self.commitment)
        with self.assertRaises(ValueError): gate.confirm_release('wrong', self.commitment)

    def test_provider_target_must_match_approved_child_and_runtime_endpoint(self):
        project = {'id': self.manifest['project'], 'pg_version': 18}
        branch = {'id': self.manifest['branch'], 'parent_id': self.manifest['parent_branch'],
                  'default': False, 'expires_at': None, 'current_state': 'ready'}
        database = {'branch_id': self.manifest['branch'], 'name': self.manifest['database'],
                    'owner_name': 'goldtech_synthetic_owner'}
        endpoint = {'type': 'read_write', 'project_id': self.manifest['project'],
                    'branch_id': self.manifest['branch'], 'host': 'ep-example.test.aws.neon.tech'}
        self.assertEqual(endpoint['host'], gate.validate_neon_target(self.manifest, project, branch, database, [endpoint]))
        branch_no_exp = {k: v for k, v in branch.items() if k != 'expires_at'}
        self.assertEqual(endpoint['host'], gate.validate_neon_target(self.manifest, project, branch_no_exp, database, [endpoint]))
        cases = [(project | {'pg_version': 19}, branch, database, [endpoint]),
                 (project, branch | {'default': True}, database, [endpoint]),
                 (project, branch | {'parent_id': 'br-other'}, database, [endpoint]),
                 (project, branch | {'current_state': 'init'}, database, [endpoint]),
                 (project, branch | {'expires_at': '2099-01-01T00:00:00Z'}, database, [endpoint]),
                 (project, branch, database | {'owner_name': 'other'}, [endpoint]),
                 (project, branch, database, [endpoint | {'host': 'ep-example-pooler.test.aws.neon.tech'}]),
                 (project, branch, database, [endpoint, endpoint])]
        for args in cases:
            with self.subTest(args=args), self.assertRaises(ValueError):
                gate.validate_neon_target(self.manifest, *args)

    def test_render_configuration_and_live_deployment_must_match_bundle(self):
        host = 'ep-example.test.aws.neon.tech'
        connection = f'Host={host};Database=goldtech_synthetic;Username=goldtech_runtime;Password=example;SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable'
        service = {'id': self.manifest['service'], 'ownerId': self.manifest['workspace'],
                   'type': 'web_service', 'autoDeploy': 'no', 'suspended': 'not_suspended',
                   'imagePath': self.manifest['current_image'],
                   'serviceDetails': {'plan': 'free', 'runtime': 'image', 'numInstances': 1,
                                      'healthCheckPath': '/health/ready', 'url': 'https://synthetic-example.onrender.com'}}
        environment = {'ASPNETCORE_ENVIRONMENT': 'Staging', 'ConnectionStrings__Database': connection,
                       'Ai__Enabled': 'false', 'Ai__AllowExternalSynthetic': 'false',
                       'Ai__SyntheticDataOnly': 'false', 'RenderIngress__Host': 'synthetic-example.onrender.com'}
        deploy = {'id': self.manifest['current_deploy'], 'status': 'live',
                  'image': {'ref': self.manifest['current_image'],
                            'sha': self.manifest['current_image'].split('@')[1]}}
        inventory = {'deployments_complete': True, 'domains_complete': True, 'domains': [],
                     'environment_groups_complete': True, 'linked_environment_groups': [],
                     'secret_files_complete': True, 'secret_files': []}
        gate.validate_render_target(self.manifest, host, service, environment, [deploy], inventory)
        cases = [(service | {'ownerId': 'tea-other'}, environment, [deploy]),
                 (service | {'autoDeploy': 'yes'}, environment, [deploy]),
                 (service, environment | {'ASPNETCORE_ENVIRONMENT': 'Development'}, [deploy]),
                 (service, environment | {'Ai__Enabled': 'true'}, [deploy]),
                 (service, environment | {'Ai__AllowExternalSynthetic': 'true'}, [deploy]),
                 (service, environment | {'Ai__SyntheticDataOnly': 'true'}, [deploy]),
                 (service, environment | {'StagingProxy__Host': 'evil.example'}, [deploy]),
                 (service, environment | {'DOTNET_STARTUP_HOOKS': '/tmp/evil.dll'}, [deploy]),
                 (service, environment | {'AI__ENABLED': 'true'}, [deploy]),
                 (service, environment | {'CONNECTIONSTRINGS__DATABASE': 'Host=elsewhere'}, [deploy]),
                 (service, environment | {'ai:enabled': 'true'}, [deploy]),
                 (service, environment | {'RenderIngress__Host': 'other.example'}, [deploy]),
                 (service, environment, [deploy | {'id': 'dep-other'}]),
                 (service, environment, [deploy, deploy | {'id': 'dep-other', 'status': 'build_in_progress'}]),
                 (service, environment, [deploy, deploy | {'id': 'dep-other', 'status': 'unrecognized'}]),
                 (service | {'serviceDetails': service['serviceDetails'] | {'numInstances': True}}, environment, [deploy]),
                 (service | {'serviceDetails': service['serviceDetails'] | {'preDeployCommand': 'change-data'}}, environment, [deploy])]
        for args in cases:
            with self.subTest(args=args), self.assertRaises(ValueError):
                gate.validate_render_target(self.manifest, host, *args, inventory)
        for changed in (inventory | {'deployments_complete': False}, inventory | {'domains': ['unexpected']},
                        inventory | {'linked_environment_groups': ['unexpected']},
                        inventory | {'secret_files': ['unexpected']}):
            with self.subTest(changed=changed), self.assertRaises(ValueError):
                gate.validate_render_target(self.manifest, host, service, environment, [deploy], changed)


if __name__ == '__main__':
    unittest.main()
