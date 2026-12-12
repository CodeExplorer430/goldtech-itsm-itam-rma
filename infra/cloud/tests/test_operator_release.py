import hashlib
import os
from pathlib import Path
import tempfile
import unittest

from infra.cloud.durable_evidence import Ledger, require_bindings


class DurableEvidenceTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.key = self.root / 'key'
        self.key.write_bytes(bytes(range(32)))
        self.key.chmod(0o600)
        self.directory = self.root / 'release'
        self.directory.mkdir(mode=0o700)
        self.ledger = Ledger(self.directory, self.key)
        self.binding = {'source_sha': 'a' * 40, 'service_id': 'srv-staging'}

    def test_authenticates_and_checks_expected_identity(self):
        self.ledger.write('durable', self.binding)
        require_bindings(self.ledger.read('durable'), self.binding)
        with self.assertRaises(ValueError):
            require_bindings(self.ledger.read('durable'), self.binding | {'service_id': 'srv-other'})

    def test_rejects_edited_record_and_insecure_key(self):
        self.ledger.write('durable', self.binding)
        file = self.directory / 'durable.json'
        file.write_bytes(file.read_bytes().replace(b'srv-staging', b'srv-other'))
        with self.assertRaises(ValueError):
            self.ledger.read('durable')
        self.key.chmod(0o644)
        with self.assertRaises(ValueError):
            Ledger(self.directory, self.key)

    def test_archive_must_match_bytes_and_cannot_be_a_link(self):
        archive = self.directory / 'backup.gpg'
        archive.write_bytes(b'ciphertext')
        archive.chmod(0o600)
        expected = hashlib.sha256(b'ciphertext').hexdigest()
        self.ledger.verify_archive('backup.gpg', expected)
        archive.write_bytes(b'changed')
        with self.assertRaises(ValueError):
            self.ledger.verify_archive('backup.gpg', expected)
        archive.unlink()
        os.symlink(self.key, archive)
        with self.assertRaises(OSError):
            self.ledger.verify_archive('backup.gpg', expected)


class RegistryAndRenderTests(unittest.TestCase):
    def test_registry_hash_covers_actual_manifest_bytes(self):
        import json
        from infra.cloud.registry_release import MANIFESTS, verify_manifest

        config = 'sha256:' + 'a' * 64
        raw = json.dumps(dict(schemaVersion=2, mediaType=MANIFESTS[0], config={'digest': config})).encode()
        digest = 'sha256:' + hashlib.sha256(raw).hexdigest()
        self.assertEqual(verify_manifest(raw, digest), config)
        with self.assertRaises(ValueError):
            verify_manifest(raw + b' ', digest)

    def test_render_service_must_match_free_singapore_workspace(self):
        from infra.cloud.render_release import NAME, POPULATED_NAME, validate_service

        service = dict(id='srv-example', name=NAME, ownerId='tea-test', type='web_service', autoDeploy='no',
                       serviceDetails=dict(plan='free', region='singapore', runtime='image', numInstances=1,
                                           healthCheckPath='/health/ready', url='https://candidate.onrender.com'))
        self.assertEqual(validate_service(service, 'tea-test'), 'https://candidate.onrender.com')
        populated = service | {'name': POPULATED_NAME}
        self.assertEqual(validate_service(populated, 'tea-test', expected_name=POPULATED_NAME), 'https://candidate.onrender.com')
        with self.assertRaises(ValueError):
            validate_service(populated, 'tea-test')
        with self.assertRaises(ValueError):
            validate_service(service, 'tea-other')
        service['serviceDetails']['plan'] = 'starter'
        with self.assertRaises(ValueError):
            validate_service(service, 'tea-test')

    def test_render_deploy_requires_verified_registry_digest(self):
        from infra.cloud.render_release import validate_deploy

        digest = 'sha256:' + 'a' * 64
        ref = 'ghcr.io/codeexplorer430/goldtech-staging@' + digest
        deploy = dict(id='dep-example', status='live', image=dict(ref=ref, sha=digest))
        validate_deploy(deploy, 'dep-example', ref)
        deploy['image']['sha'] = 'sha256:' + 'b' * 64
        with self.assertRaises(ValueError):
            validate_deploy(deploy, 'dep-example', ref)

    def test_qa_branch_cannot_point_at_durable_target_or_parent(self):
        from unittest.mock import patch
        from infra.cloud import durable_database as db

        with patch.object(db, 'neon_get', return_value={'branch': {
            'id': 'br-cold-surf-bi7vni8w', 'parent_id': 'br-billowing-bar-bi2x7s9z',
            'name': 'goldtech-synthetic-staging', 'default': False, 'current_state': 'ready',
            'expires_at': None,
        }}):
            with self.assertRaises(ValueError):
                db.qa_target('br-cold-surf-bi7vni8w')


class RenderRetries(unittest.TestCase):
    def test_unresolved_request_cannot_send_a_second_deploy(self):
        from unittest.mock import Mock
        from infra.cloud.render_release import Render

        client = object.__new__(Render)
        client.environment = Mock(return_value={'setting': 'value'})
        client.current = Mock(return_value=[])
        client.api = Mock()
        ledger = Mock()
        ledger.read.return_value = dict(service_id='srv-staging', image='image',
                                        previous_ids=[], requested=True)
        with self.assertRaisesRegex(ValueError, 'unknown outcome'):
            client.deploy('srv-staging', 'image', {'setting': 'value'}, ledger, 'durable')
        client.api.assert_not_called()

    def test_inflight_deploy_rejects_changed_provider_environment(self):
        from unittest.mock import Mock
        from infra.cloud.render_release import Render

        client = object.__new__(Render)
        client.environment = Mock(return_value={'setting': 'changed'})
        client.api = Mock()
        ledger = Mock()
        ledger.read.return_value = dict(service_id='srv-staging', image='image',
                                        previous_ids=[], deploy_id='dep-staging')
        with self.assertRaisesRegex(ValueError, 'environment drift'):
            client.deploy('srv-staging', 'image', {'setting': 'value'}, ledger, 'durable')
        client.api.assert_not_called()


class ReviewRegressions(unittest.TestCase):
    def test_durable_failure_rolls_back_bound_workspace(self):
        import json
        from types import SimpleNamespace
        from unittest.mock import Mock, patch
        from infra.cloud import operator_release as operator

        qa = dict(service_id='srv-staging', origin='https://example.onrender.com',
                  qa_target='qa', deploy_id='dep-qa')
        for failing_step in ('deploy', 'smoke'):
            with self.subTest(failing_step=failing_step), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                (root / 'durable-operation.json').touch()
                (root / 'durable-runtime').write_text('a' * 64)
                (root / 'seed-accounts.json').write_text(json.dumps(dict(target=operator.TARGET, accounts={
                    'sales-01@goldtech.example': 'example', 'sales-02@goldtech.example': 'example',
                })))
                for name in ('durable-runtime', 'seed-accounts.json'):
                    (root / name).chmod(0o600)
                ledger = Mock(directory=root)
                render = Mock(workspace='tea-tested')
                smoke = Mock()
                failure = ValueError(failing_step)
                if failing_step == 'deploy':
                    render.deploy.side_effect = failure
                else:
                    smoke.edge.side_effect = failure
                args = SimpleNamespace(command='deploy', image='image', sha='sha')
                with (patch.object(operator, 'verify_durable'), patch.object(operator, 'preflight'),
                      patch.object(operator, 'rollback') as rollback, patch.object(operator, 'Smoke', return_value=smoke),
                      patch.object(operator.db, 'connection_string'), patch.dict(os.environ, GH_TOKEN='testing')):
                    with self.assertRaises(ValueError) as error:
                        operator.operate_durable(args, ledger, {}, qa, render, {}, 'marker')
                self.assertIs(error.exception, failure)
                rollback.assert_called_once_with(ledger, 'tea-tested', render)

    def test_dependency_failures_prevent_signing_scan_evidence(self):
        import json
        from types import SimpleNamespace
        from unittest.mock import Mock, patch
        from infra.cloud import operator_release as operator

        image = 'image'
        good = dict(SchemaVersion=2, Metadata={'RepoDigests': [image]}, Results=[{'Target': 'image'}])
        invalid = (b'not-json', b'{}', b'{"Results":[]}', b'{"Results":[null]}',
                   json.dumps(good | {'Results': [{'Target': 'deps', 'Secrets': [{}]}]}).encode(),
                   json.dumps(good | {'Results': [{'Target': 'deps', 'Vulnerabilities': [{'Severity': 'HIGH'}]}]}).encode())
        for dependency in invalid:
            with self.subTest(dependency=dependency), tempfile.TemporaryDirectory() as directory:
                ledger = Mock(directory=Path(directory))
                with patch.object(operator.db.ops, 'run', side_effect=[b'', json.dumps(good).encode(), dependency, b'version']):
                    with self.assertRaises(ValueError):
                        operator.make_reports(SimpleNamespace(image=image), ledger)
                ledger.write.assert_not_called()

    def test_edge_rejects_missing_headers_openapi_and_unsanitized_problem(self):
        from unittest.mock import Mock
        from infra.cloud.render_release import Smoke

        response_headers = {'Strict-Transport-Security': 'max-age=31536000',
                            'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer',
                            'Cache-Control': 'no-store', 'Content-Security-Policy': "frame-ancestors 'none'"}
        problem = dict(status=400, title='Invalid login input', code='http_400', correlationId='test-id',
                       traceId='00-12345678901234567890123456789012-1234567890123456-00')
        for failure in (None, 'header', 'openapi', 'problem', 'unsafe-id'):
            with self.subTest(failure=failure):
                smoke = Smoke('https://example.onrender.com')
                smoke.wait_ready = Mock()
                calls = []
                def call(path, expected, **kwargs):
                    calls.append(path)
                    if path == '/api/v1/auth/login':
                        extra = {'problem': {'detail': 'at Application.Throw()'},
                                 'unsafe-id': {'traceId': 'at Application.Throw()'}}
                        return {'Content-Type': 'application/problem+json'}, problem | extra.get(failure, {})
                    if path == '/openapi/v1.json':
                        self.assertEqual(expected, {404})
                        if failure == 'openapi':
                            raise ValueError('OpenAPI is exposed')
                    if 'origin' in kwargs:
                        return {'Location': smoke.origin}, None
                    headers = response_headers.copy()
                    if failure == 'header':
                        headers.pop('X-Content-Type-Options')
                    return headers, None
                smoke.call = call
                if failure:
                    with self.assertRaises(ValueError):
                        smoke.edge()
                else:
                    smoke.edge()
                    self.assertIn('/openapi/v1.json', calls)
                    self.assertIn('/api/v1/auth/login', calls)

    def test_signed_retry_resumes_both_phases_before_polling(self):
        from unittest.mock import Mock, call
        from infra.cloud.render_release import Render

        for phase in ('qa', 'durable'):
            with self.subTest(phase=phase):
                service_id = 'srv-staging'
                digest = 'sha256:' + 'a' * 64
                image = 'ghcr.io/codeexplorer430/goldtech-staging@' + digest
                settings = {'setting': 'value'}
                deploy = dict(id='dep-staging', status='live', image=dict(ref=image, sha=digest))
                render = object.__new__(Render)
                render.environment = Mock(return_value=settings)
                suspended = ({'suspended': 'suspended', 'imagePath': image}, None)
                render.service = Mock(side_effect=[suspended, suspended, ({'suspended': 'not_suspended'}, None)])
                render.api = Mock(side_effect=[None, deploy, [{'deploy': deploy}]])
                ledger = Mock()
                ledger.read.return_value = dict(service_id=service_id, image=image, requested=True,
                                                previous_ids=[], deploy_id=deploy['id'])
                self.assertEqual(render.deploy(service_id, image, settings, ledger, phase), deploy['id'])
                ledger.read.assert_called_once_with(phase + '-operation')
                self.assertEqual(render.api.call_args_list, [
                    call('/services/srv-staging/resume', method='POST'),
                    call('/services/srv-staging/deploys/dep-staging'),
                    call('/services/srv-staging/deploys?limit=20'),
                ])
