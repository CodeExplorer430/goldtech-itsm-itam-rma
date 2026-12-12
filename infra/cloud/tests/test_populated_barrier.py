from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import tempfile
import unittest

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as gate
from infra.cloud.durable_evidence import Ledger


class FakeRender:
    def __init__(self, service_id, suspended='not_suspended'):
        self.service_id = service_id
        self.suspended = suspended

    def set_suspended(self, service_id, flag):
        assert service_id == self.service_id
        self.suspended = 'suspended' if flag else 'not_suspended'

    def service(self, service_id):
        assert service_id == self.service_id
        return {'id': service_id, 'suspended': self.suspended}, 'https://synthetic.onrender.com'


class FakeDb:
    def __init__(self):
        self.runtime_can_login = True
        self.runtime_has_connect = True
        self.public_has_connect = True
        self.non_operator_sessions = 0
        self.queries = []

    def exec_sql(self, query):
        self.queries.append(query)
        if 'ALTER ROLE goldtech_runtime NOLOGIN' in query:
            self.public_has_connect = False
            self.runtime_has_connect = False
            self.runtime_can_login = False
            return ''
        if 'ALTER ROLE goldtech_runtime LOGIN' in query:
            self.public_has_connect = False
            self.runtime_has_connect = True
            self.runtime_can_login = True
            return ''
        if 'runtime_can_login' in query:
            return json.dumps({
                'runtime_can_login': self.runtime_can_login,
                'runtime_has_connect': self.runtime_has_connect,
                'public_has_connect': self.public_has_connect,
                'non_operator_sessions': self.non_operator_sessions,
            })
        return ''


class PopulatedBarrierTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        root = Path(self.tmp.name)
        ledger_dir = root / 'release'; ledger_dir.mkdir(mode=0o700)
        key = root / 'key'; key.write_bytes(b'k' * 32); key.chmod(0o600)
        self.ledger = Ledger(ledger_dir, key)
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
            'expected_migrations': ['20261101120408_InitialPilot'],
            'rehearsal_sha256': 'f' * 64,
            'image_scan_sha256': '1' * 64,
            'dependency_scan_sha256': '2' * 64,
            'barrier_contract_sha256': '3' * 64,
            'recovery_plan_sha256': '4' * 64,
        }
        self.contract = {
            'version': 1,
            'target_sha256': gate.target_digest(self.manifest),
            'service_id': self.manifest['service'],
            'database': 'goldtech_synthetic',
            'owner_role': 'goldtech_synthetic_owner',
            'runtime_role': 'goldtech_runtime',
            'max_duration_seconds': 1800,
            'canary_accounts': ['sales-01@goldtech.example', 'tech-01@goldtech.example'],
            'canary_ticket_ids': ['11111111-1111-4111-8111-111111111111'],
            'allowed_canary_operations': ['read_ticket', 'record_work_log', 'verify_diagnosis'],
            'deny_ordinary_login': True,
            'deny_unrelated_writes': True,
            'rbac_csrf_enforced': True,
            'fail_closed_on_expiry': True,
        }
        self.contract_hash = barrier.contract_digest(self.contract)
        self.manifest['barrier_contract_sha256'] = self.contract_hash
        self.render = FakeRender(self.manifest['service'])
        self.db = FakeDb()
        self.now = datetime(2026, 12, 12, 5, 0, tzinfo=timezone.utc)

    def test_contract_validation_and_canary_scope_enforcement(self):
        for field, bad in [
            ('deny_ordinary_login', False),
            ('deny_unrelated_writes', False),
            ('rbac_csrf_enforced', False),
            ('fail_closed_on_expiry', False),
            ('max_duration_seconds', 30),
            ('canary_accounts', ['external@evil.example']),
            ('canary_ticket_ids', ['not-a-uuid']),
            ('allowed_canary_operations', ['delete_everything']),
        ]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                barrier.validate_contract(self.contract | {field: bad})
        barrier.validate_canary_request(
            self.contract, account='sales-01@goldtech.example',
            ticket_id='11111111-1111-4111-8111-111111111111', operation='verify_diagnosis',
        )
        for kwargs in [
            dict(account='other@goldtech.example', ticket_id='11111111-1111-4111-8111-111111111111', operation='read_ticket'),
            dict(account='sales-01@goldtech.example', ticket_id='22222222-2222-4222-8222-222222222222', operation='read_ticket'),
            dict(account='sales-01@goldtech.example', ticket_id='11111111-1111-4111-8111-111111111111', operation='read_rma'),
            dict(account='sales-01@goldtech.example', ticket_id='11111111-1111-4111-8111-111111111111', operation='read_ticket', authenticated_session=False),
            dict(account='sales-01@goldtech.example', ticket_id='11111111-1111-4111-8111-111111111111', operation='read_ticket', csrf_verified=False),
        ]:
            with self.subTest(kwargs=kwargs), self.assertRaises(ValueError):
                barrier.validate_canary_request(self.contract, **kwargs)

    def test_engage_verify_canary_reengage_and_release_lifecycle(self):
        engaged = barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        self.assertEqual('engaged', engaged['state'])
        self.assertEqual('suspended', self.render.suspended)
        self.assertFalse(self.db.runtime_can_login)
        self.assertFalse(self.db.runtime_has_connect)
        self.assertFalse(self.db.public_has_connect)
        barrier.verify_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now + timedelta(minutes=5))

        # Enter scoped canary window
        canary = barrier.enter_canary_window(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            deploy_id='dep-new123', canary_duration_seconds=300, now=self.now + timedelta(minutes=5),
        )
        self.assertEqual('canary', canary['state'])
        self.assertTrue(self.db.runtime_can_login)
        self.assertFalse(self.db.public_has_connect)
        barrier.verify_barrier(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            allow_canary=True, now=self.now + timedelta(minutes=7),
        )

        # Canary expiry fails closed
        with self.assertRaises(ValueError):
            barrier.verify_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                allow_canary=True, now=self.now + timedelta(minutes=11),
            )

        # Re-engage on failure locks Render and DB again
        reengaged = barrier.reengage_barrier(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            reason='readiness_failed', now=self.now + timedelta(minutes=11),
        )
        self.assertEqual('engaged', reengaged['state'])
        self.assertEqual('suspended', self.render.suspended)
        self.assertFalse(self.db.runtime_can_login)

        # Release fails without verified acceptance
        with self.assertRaises(ValueError):
            barrier.release_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                {'acceptance_passed': False}, now=self.now + timedelta(minutes=12),
            )

        # Release succeeds with authenticated acceptance record
        acceptance = {
            'acceptance_passed': True,
            'target_sha256': self.contract['target_sha256'],
            'barrier_contract_sha256': self.contract_hash,
            'candidate_image': self.manifest['candidate_image'],
            'deploy_id': 'dep-new123',
        }
        released = barrier.release_barrier(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            acceptance, now=self.now + timedelta(minutes=12),
        )
        self.assertEqual('released', released['state'])
        self.assertEqual('not_suspended', self.render.suspended)
        self.assertTrue(self.db.runtime_can_login)
        self.assertFalse(self.db.public_has_connect)

    def test_barrier_fails_closed_when_sessions_remain_state_drifts_or_expired(self):
        self.db.non_operator_sessions = 1
        with self.assertRaises(ValueError):
            barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        self.db.non_operator_sessions = 0
        barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)

        # Barrier expired
        with self.assertRaises(ValueError):
            barrier.verify_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                now=self.now + timedelta(seconds=1801),
            )

        # Render resumed externally during barrier -> fail closed
        self.render.suspended = 'not_suspended'
        with self.assertRaises(ValueError):
            barrier.verify_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        self.render.suspended = 'suspended'

        # DB runtime re-enabled externally -> fail closed
        self.db.runtime_can_login = True
        with self.assertRaises(ValueError):
            barrier.verify_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)


if __name__ == '__main__':
    unittest.main()
