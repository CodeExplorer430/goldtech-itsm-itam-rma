from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import tempfile
import unittest

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as gate
from infra.cloud.durable_evidence import Ledger
from infra.cloud.populated_rehearsal_sql import make_rehearsal_smoke


class FakeRender:
    def __init__(self, service_id, suspended='not_suspended', image=None):
        self.service_id = service_id
        self.suspended = suspended
        self.image = image or ('ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64)
        self.deploy_id = 'dep-example123'
        self.env = {'ASPNETCORE_ENVIRONMENT': 'Staging', 'Ai__Enabled': 'false'}
        self.fail_suspend = False
        self.fail_deploy = False
        self.deploy_calls = []

    def set_suspended(self, service_id, flag):
        assert service_id == self.service_id
        if self.fail_suspend:
            raise ValueError('Simulated Render API outage')
        self.suspended = 'suspended' if flag else 'not_suspended'

    def service(self, service_id):
        assert service_id == self.service_id
        return {'id': service_id, 'suspended': self.suspended, 'imagePath': self.image}, 'https://synthetic.onrender.com'

    def environment(self, service_id):
        return dict(self.env)

    def current(self, service_id):
        return [{'id': self.deploy_id, 'status': 'live',
                 'image': {'ref': self.image, 'sha': self.image.split('@')[1]}}]

    def deploy(self, service_id, image, settings, ledger, phase):
        if self.fail_deploy or self.fail_suspend:
            raise ValueError('Simulated Render deploy/resume outage')
        self.deploy_calls.append((phase, image, dict(settings)))
        self.image = image
        self.env = dict(settings)
        self.suspended = 'not_suspended'
        if phase == 'release':
            self.deploy_id = 'dep-rel123'
        elif phase.endswith('-closed'):
            self.deploy_id = 'dep-closed123'
        else:
            self.deploy_id = 'dep-new123'
        return self.deploy_id


class FakeDb:
    def __init__(self):
        self.runtime_can_login = True
        self.runtime_has_connect = True
        self.public_has_connect = True
        self.non_operator_sessions = 0
        self.prepared_xacts = 0
        self.unexpected_login_connectors = 0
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
                'prepared_xacts': self.prepared_xacts,
                'unexpected_login_connectors': self.unexpected_login_connectors,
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
            'version': 1, 'nonce': '0123456789abcdef' * 4,
            'project': 'project-example-1234', 'branch': 'br-staging-example-1234',
            'parent_branch': 'br-parent-example-1234', 'database': 'goldtech_synthetic',
            'workspace': 'tea-example123', 'service': 'srv-example123', 'current_deploy': 'dep-example123',
            'source_sha': 'a' * 40, 'reviewed_head': 'b' * 40, 'reviewed_pr': 139,
            'current_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64,
            'candidate_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64,
            'image_config_digest': 'sha256:' + 'e' * 64,
            'expected_migrations': ['20261101120408_InitialPilot'],
            'rehearsal_sha256': 'f' * 64, 'image_scan_sha256': '1' * 64,
            'dependency_scan_sha256': '2' * 64, 'barrier_contract_sha256': '3' * 64,
            'recovery_plan_sha256': '4' * 64,
        }
        self.contract = {
            'version': 1, 'target_sha256': gate.target_digest(self.manifest),
            'service_id': self.manifest['service'], 'database': 'goldtech_synthetic',
            'owner_role': 'goldtech_synthetic_owner', 'runtime_role': 'goldtech_runtime',
            'max_duration_seconds': 1800,
            'canary_accounts': ['sales-01@goldtech.example', 'tech-01@goldtech.example'],
            'canary_ticket_ids': ['11111111-1111-4111-8111-111111111111'],
            'allowed_canary_operations': ['read_ticket', 'record_work_log', 'verify_diagnosis'],
            'deny_ordinary_login': True, 'deny_unrelated_writes': True,
            'rbac_csrf_enforced': True, 'fail_closed_on_expiry': True,
        }
        self.contract_hash = barrier.contract_digest(self.contract)
        self.manifest['barrier_contract_sha256'] = self.contract_hash
        self.render = FakeRender(self.manifest['service'])
        self.db = FakeDb()
        self.now = datetime(2026, 12, 12, 5, 0, tzinfo=timezone.utc)

    def test_contract_validation_and_canary_scope_enforcement(self):
        for field, bad in [
            ('deny_ordinary_login', False), ('deny_unrelated_writes', False),
            ('rbac_csrf_enforced', False), ('fail_closed_on_expiry', False),
            ('max_duration_seconds', 30), ('canary_accounts', ['external@evil.example']),
            ('canary_ticket_ids', ['not-a-uuid']), ('allowed_canary_operations', ['delete_everything']),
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

    def test_engage_verify_canary_reengage_preserves_ttl_and_strict_release(self):
        engaged = barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        initial_expiry = engaged['expires_at']
        self.assertEqual('engaged', engaged['state'])
        self.assertEqual('suspended', self.render.suspended)
        self.assertFalse(self.db.runtime_can_login)

        # Enter scoped canary window -> two-stage closed->canary real Render deploys
        smoke = make_rehearsal_smoke(self.render)
        canary = barrier.enter_canary_window(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            deploy_id='dep-new123', canary_duration_seconds=300, now=self.now + timedelta(minutes=5),
            smoke_factory=smoke,
        )
        self.assertEqual('canary', canary['state'])
        self.assertEqual('canary', self.render.env['MaintenanceBarrier__Mode'])
        self.assertEqual('sales-01@goldtech.example,tech-01@goldtech.example', self.render.env['MaintenanceBarrier__CanaryAccounts'])

        # Re-engage preserves initial expires_at (never extends TTL)
        reengaged = barrier.reengage_barrier(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            reason='readiness_failed', now=self.now + timedelta(minutes=11),
        )
        self.assertEqual(initial_expiry, reengaged['expires_at'])
        self.assertEqual('engaged', reengaged['state'])

        # H3: release_barrier refuses 'engaged' state
        acceptance = {
            'acceptance_passed': True, 'target_sha256': self.contract['target_sha256'],
            'barrier_contract_sha256': self.contract_hash,
            'candidate_image': self.manifest['candidate_image'], 'deploy_id': 'dep-new123',
        }
        with self.assertRaises(ValueError):
            barrier.release_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                acceptance, now=self.now + timedelta(minutes=12),
            )

        # Re-enter canary, reject mismatched deploy_id or expired canary, succeed on exact match
        barrier.enter_canary_window(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            deploy_id='dep-new123', canary_duration_seconds=300, now=self.now + timedelta(minutes=12),
            smoke_factory=smoke,
        )
        with self.assertRaises(ValueError):
            barrier.release_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                acceptance | {'deploy_id': 'dep-wrong'}, now=self.now + timedelta(minutes=13),
            )
        with self.assertRaises(ValueError):
            barrier.release_barrier(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                acceptance, now=self.now + timedelta(minutes=18),
            )
        class OpenSmoke:
            def __init__(self, origin): pass
            def edge(self):
                if 'MaintenanceBarrier__Mode' in self_render.env:
                    raise ValueError('Barrier still active after reload')

        self_render = self.render
        released = barrier.release_barrier(
            self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
            acceptance, now=self.now + timedelta(minutes=13), smoke_factory=OpenSmoke,
        )
        self.assertEqual('released', released['state'])
        self.assertEqual('dep-rel123', released['deploy_id'])
        self.assertTrue(released['post_release_edge_verified'])
        self.assertNotIn('MaintenanceBarrier__Mode', self.render.env)
        self.assertEqual('release', self.render.deploy_calls[-1][0])

    def test_db_locked_first_on_render_outage_and_h2_guards_fail_closed(self):
        # H1/F-13: Render API failure still leaves DB locked and persists containment_failed
        self.render.fail_suspend = True
        with self.assertRaises(barrier.ContainmentError):
            barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        self.assertFalse(self.db.runtime_can_login)
        self.assertFalse(self.db.runtime_has_connect)
        self.assertEqual('containment_failed', self.ledger.read('barrier')['state'])
        self.render.fail_suspend = False

        # H2: prepared_xacts and unexpected_login_connectors fail closed
        for attr in ('non_operator_sessions', 'prepared_xacts', 'unexpected_login_connectors'):
            setattr(self.db, attr, 1)
            with self.subTest(attr=attr), self.assertRaises(ValueError):
                barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
            setattr(self.db, attr, 0)

        # H1/F-13: enter_canary_window keeps DB locked and records containment_failed if Render suspend fails
        barrier.engage_barrier(self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest, now=self.now)
        self.render.fail_suspend = True
        with self.assertRaises(barrier.ContainmentError):
            barrier.enter_canary_window(
                self.ledger, self.render, self.db.exec_sql, self.contract, self.manifest,
                deploy_id='dep-new123', now=self.now, smoke_factory=make_rehearsal_smoke(self.render),
            )
        self.assertFalse(self.db.runtime_can_login)
        self.assertEqual('containment_failed', self.ledger.read('barrier')['state'])


if __name__ == '__main__':
    unittest.main()
