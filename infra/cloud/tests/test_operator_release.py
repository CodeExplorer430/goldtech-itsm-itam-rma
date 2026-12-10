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
        from infra.cloud.render_release import NAME, validate_service

        service = dict(id='srv-example', name=NAME, ownerId='tea-test', type='web_service', autoDeploy='no',
                       serviceDetails=dict(plan='free', region='singapore', runtime='image', numInstances=1,
                                           healthCheckPath='/health/ready', url='https://candidate.onrender.com'))
        self.assertEqual(validate_service(service, 'tea-test'), 'https://candidate.onrender.com')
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
