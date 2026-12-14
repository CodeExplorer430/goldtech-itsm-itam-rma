"""Regression & fault-injection tests for F-07 (post-cutover recovery) and F-08 (CLI canary & forward-fix)."""
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_canary as canary
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_release as release
from infra.cloud.durable_evidence import canonical
from infra.cloud.render_release import STRICT_CSP
from infra.cloud.tests._stateful_render_sim import (
    StatefulRenderSimulator,
    TrackedDatabase,
    build_release_fixture,
    make_stateful_smoke,
)


class _HealthyLock:
    def assert_held(self, *, exec_sql=None):
        return True


class _CanaryApiSmoke:
    """Stateful mock of live Render API endpoints under MaintenanceBarrier=canary."""

    def __init__(self, origin, *, contract, canary_token='tok-canary', non_canary_token='tok-other',
                 ticket_read_status=200, non_canary_status=503, me_account=None):
        self.origin = origin
        self.contract = contract
        self.canary_token = canary_token
        self.non_canary_token = non_canary_token
        self.ticket_read_status = ticket_read_status
        self.non_canary_status = non_canary_status
        self.me_account = me_account or contract['canary_accounts'][0]
        self.logged_out = False
        self.calls = []
        self.worklog_written = False

    def call(self, path, expected, *, payload=None, headers=None, method=None, origin=None, return_status=False):
        headers = headers or {}
        self.calls.append((path, payload is not None, dict(headers)))
        auth = headers.get('Authorization', '')
        cookie = headers.get('Cookie', '')
        is_canary = (auth == f'Bearer {self.canary_token}') and not self.logged_out
        canary_tid = self.contract['canary_ticket_ids'][0]

        if path == '/':
            status, hdrs, body = 200, {
                'Strict-Transport-Security': 'max-age=31536000',
                'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer',
                'Cache-Control': 'no-store', 'Content-Security-Policy': STRICT_CSP,
                'Permissions-Policy': 'camera=(), microphone=(), geolocation=()',
            }, None
        elif path == '/api/v1/auth/login':
            status, hdrs, body = 503, {'Content-Type': 'application/problem+json'}, {
                'status': 503, 'code': 'maintenance_barrier',
            }
        elif path == '/api/v1/auth/logout' and is_canary:
            self.logged_out = True
            status, hdrs, body = 204, {}, None
        elif path == '/api/v1/auth/me':
            if is_canary:
                status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'username': self.me_account}
            elif self.logged_out:
                status, hdrs, body = 401, {'Content-Type': 'application/problem+json'}, {'status': 401}
            else:
                status, hdrs, body = 503, {'Content-Type': 'application/problem+json'}, {
                    'status': 503, 'code': 'maintenance_barrier',
                }
        elif path == '/api/v1/auth/csrf' and cookie == '__Host-Goldtech=valid':
            status, hdrs, body = 200, {'Content-Type': 'application/json'}, {'token': 'csrf-123'}
        elif path == f'/api/v1/tickets/{canary_tid}/worklogs' and cookie == '__Host-Goldtech=valid' and 'X-CSRF-TOKEN' not in headers:
            status, hdrs, body = 400, {'Content-Type': 'application/problem+json'}, {'status': 400, 'title': 'csrf_validation_failed'}
        elif path == f'/api/v1/tickets/{canary_tid}' and is_canary:
            status = self.ticket_read_status
            hdrs, body = ({'Content-Type': 'application/json', 'ETag': '"2"'}, {'id': canary_tid, 'version': 2}) if status == 200 else ({}, None)
        elif path in (f'/api/v1/tickets/{canary_tid}/history', f'/api/v1/tickets/{canary_tid}/diagnosis',
                      '/api/v1/assets', '/api/v1/product-service-cases') and is_canary:
            status, hdrs, body = 200, {'Content-Type': 'application/json'}, {}
        elif path == f'/api/v1/tickets/{canary_tid}/worklogs' and is_canary and payload is not None:
            if not headers.get('Idempotency-Key') or headers.get('If-Match') != '"2"':
                status, hdrs, body = 400, {}, None
            else:
                self.worklog_written = True
                status, hdrs, body = 201, {'Content-Type': 'application/json'}, {'id': canary_tid, 'version': 3}
        elif path.startswith('/api/v1/tickets/') and is_canary:
            status = self.non_canary_status
            hdrs = {'Content-Type': 'application/problem+json'} if status == 503 else {'Content-Type': 'application/json'}
            body = {'status': 503, 'code': 'maintenance_barrier'} if status == 503 else {'id': 'leaked'}
        else:
            status, hdrs, body = 503, {'Content-Type': 'application/problem+json'}, {
                'status': 503, 'code': 'maintenance_barrier',
            }

        if status not in expected:
            raise ValueError(f'Unexpected HTTP {status} on {path}')
        return status if return_status else (hdrs, body)


class PopulatedRecoveryAndCanaryTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.fx = build_release_fixture(self.root)
        self.timeline = []
        self.db = TrackedDatabase(self.fx['expected_migrations'], self.timeline)
        self.sim = StatefulRenderSimulator(self.fx['manifest'], self.fx['host'], self.db, self.timeline)
        self.lock = _HealthyLock()

    def _auth(self, **extra):
        return {
            'render': self.sim, 'exec_sql': self.db.exec_sql, 'owner_env': {'PGHOST': self.fx['host']},
            'lock_guard': self.lock, 'auth_bundle': self.fx['github_bundle'],
            'main_verifier': lambda sha, tok: None,
            'image_verifier': lambda img, sha: self.fx['image_config'],
            'require_fresh_auth': True,
        } | extra

    def _complete_initial_release(self):
        svc, _ = self.sim.service(self.fx['manifest']['service'])
        render_inv = {
            'service': svc, 'environment': self.sim.environment(self.fx['manifest']['service']),
            'deployments': self.sim.current(self.fx['manifest']['service']),
            'inventory': {'deployments_complete': True, 'domains_complete': True, 'domains': [],
                          'environment_groups_complete': True, 'linked_environment_groups': [],
                          'secret_files_complete': True, 'secret_files': []},
        }
        release.cmd_preflight(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'],
            self.fx['contract'], self.fx['recovery_plan'],
            provider=self.fx['provider'], render_inventory=render_inv,
            github_bundle=self.fx['github_bundle'], exec_sql=self.db.exec_sql,
            owner_env={'PGHOST': self.fx['host']}, root=self.fx['repo'],
            image_verifier=lambda img, sha: self.fx['image_config'], main_verifier=lambda s, t: None,
        )
        release.cmd_backup(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            provider=self.fx['provider'], archive_path=self.root / 'pre.dump.gpg',
            key_path=self.root / 'rec.key', capturer=lambda *a, **k: 'f' * 64,
            restore_verifier=lambda *a, **k: {'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True, 'post_restore_invalidation_verified': True},
            **self._auth(),
        )
        def ok_mig(img, env):
            self.db.migrations.append(self.fx['missing_migration'])
            self.db.extra_cols = True
        release.cmd_migrate(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            root=self.fx['repo'], migrate_runner=ok_mig, **self._auth(),
        )
        smoke = make_stateful_smoke(self.sim, self.db)
        release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **self._auth(smoke_factory=smoke),
        )
        release.cmd_verify(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **self._auth(smoke_factory=smoke),
        )
        release.cmd_complete(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **self._auth(smoke_factory=smoke),
        )
        return smoke

    # --- F-07: Post-cutover recovery, fresh TTL, repeated attempts, ambiguous outcomes ---

    def test_f07_immediate_post_cutover_and_repeated_recovery_attempts_preserve_release_history(self):
        smoke = self._complete_initial_release()
        ledger = self.fx['ledger']
        original_checkpoints = {
            name: ledger.read(name)
            for name in ('preflight', 'backup', 'migrate', 'deploy', 'verify', 'complete', 'release-operation')
        }
        rec_img = self.fx['recovery_plan']['recovery_image']
        rec_cfg = self.fx['recovery_plan']['recovery_config_digest']

        # Attempt 1: immediate post-cutover recovery
        start1 = len(self.timeline)
        rec1 = release.cmd_recover(
            ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], self.fx['recovery_plan'],
            **self._auth(image_verifier=lambda i, s: rec_cfg, smoke_factory=smoke),
        )
        self.assertEqual(1, rec1['attempt_number'])
        self.assertEqual('released', ledger.read('barrier')['state'])
        self.sim.assert_zero_unsafe_unlock_invariant(rec_img, start_index=start1)

        # Attempt 2: repeated post-cutover recovery allocates a NEW unique attempt_id & phases!
        start2 = len(self.timeline)
        rec2 = release.cmd_recover(
            ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], self.fx['recovery_plan'],
            **self._auth(image_verifier=lambda i, s: rec_cfg, smoke_factory=smoke),
        )
        self.assertEqual(2, rec2['attempt_number'])
        self.assertNotEqual(rec1['attempt_id'], rec2['attempt_id'])
        self.assertNotEqual(rec1['release_deploy_id'], rec2['release_deploy_id'])
        self.sim.assert_zero_unsafe_unlock_invariant(rec_img, start_index=start2)

        # Recovery history records both attempts; ALL original release checkpoints remain untouched!
        history = ledger.read('recovery-history')
        self.assertEqual(2, len(history['attempts']))
        self.assertTrue(all(a['status'] == 'completed' for a in history['attempts']))
        for name, before in original_checkpoints.items():
            self.assertEqual(before, ledger.read(name), f'Original checkpoint {name} was mutated')

    def test_f07_recovery_succeeds_after_initial_barrier_ttl_and_24h_preflight_expiry(self):
        smoke = self._complete_initial_release()
        ledger = self.fx['ledger']
        # Age preflight.json to 48 hours ago (past 24h fresh() limit)
        old_pf = ledger.read('preflight') | {
            'recorded_at': (datetime.now(timezone.utc) - timedelta(hours=48)).isoformat(),
        }
        ledger.write('preflight', old_pf)
        # Run recovery 3 hours in the future (well past initial 1800s barrier TTL!)
        future_now = datetime.now(timezone.utc) + timedelta(hours=3)
        rec_cfg = self.fx['recovery_plan']['recovery_config_digest']
        rec = release.cmd_recover(
            ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], self.fx['recovery_plan'],
            now=future_now, recovery_duration_seconds=900,
            **self._auth(image_verifier=lambda i, s: rec_cfg, smoke_factory=smoke),
        )
        self.assertTrue(rec['recovery_verified'])
        bar = ledger.read('barrier')
        self.assertEqual('released', bar['state'])
        # Confirm fresh bounded recovery window (900s from future_now) was issued
        self.assertEqual((future_now + timedelta(seconds=900)).isoformat(), bar['expires_at'])

    def test_f07_ambiguous_provider_outcome_during_recovery_reconciles_same_attempt_and_fails_closed(self):
        smoke = self._complete_initial_release()
        ledger = self.fx['ledger']
        rec_cfg = self.fx['recovery_plan']['recovery_config_digest']
        self.sim.fail_on_deploy_post = 'error_before_create'
        with self.assertRaises(ValueError):
            release.cmd_recover(
                ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], self.fx['recovery_plan'],
                **self._auth(image_verifier=lambda i, s: rec_cfg, smoke_factory=smoke),
            )
        history = ledger.read('recovery-history')
        self.assertEqual(1, len(history['attempts']))
        self.assertEqual('in_progress', history['attempts'][0]['status'])
        attempt_id = history['attempts'][0]['attempt_id']
        # Retry must reuse the SAME attempt_id and fail closed on unknown outcome (no duplicate attempt!)
        self.sim.fail_on_deploy_post = None
        with self.assertRaisesRegex(ValueError, 'unknown outcome'):
            release.cmd_recover(
                ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], self.fx['recovery_plan'],
                **self._auth(image_verifier=lambda i, s: rec_cfg, smoke_factory=smoke),
            )
        history_after = ledger.read('recovery-history')
        self.assertEqual(1, len(history_after['attempts']))
        self.assertEqual(attempt_id, history_after['attempts'][0]['attempt_id'])

    # --- F-08: CLI authenticated HTTP canary probe & reviewed forward-fix runner ---

    def test_f08_cli_verify_fails_closed_without_canary_credentials_and_executes_full_http_probe(self):
        self._complete_initial_release()
        # 1. CLI _dispatch_cli for verify WITHOUT --canary-credentials MUST fail closed!
        args = SimpleNamespace(command='verify', release_approval_comment=11, canary_credentials=None)
        with patch.object(release, '_owner_sql_runner', return_value=self.db.exec_sql), \
                patch.object(release, '_load_release_approval_bundle', return_value=self.fx['github_bundle']):
            with self.assertRaisesRegex(ValueError, 'canary-credentials'):
                release._dispatch_cli(
                    args, self.fx['ledger'], self.fx['manifest'], self.fx['commitment'],
                    self.fx['contract'], self.fx['recovery_plan'], self.sim,
                    {'PGHOST': self.fx['host']}, 'goldtech-populated-' + 'a' * 32,
                )

        # 2. Full contract with read_ticket, record_work_log, read_asset, read_rma
        full_contract = self.fx['contract'] | {
            'allowed_canary_operations': ['read_asset', 'read_rma', 'read_ticket', 'record_work_log'],
        }
        creds = {
            'account': full_contract['canary_accounts'][0],
            'bearer_token': 'tok-canary',
            'session_cookie': '__Host-Goldtech=valid',
            'non_canary_bearer_token': 'tok-other',
        }
        captured = []
        def factory(origin):
            s = _CanaryApiSmoke(origin, contract=full_contract)
            captured.append(s)
            return s
        probe = canary.build_http_canary_probe(creds, smoke_factory=factory, require_strict_csp=True)
        probe('https://synthetic-example.onrender.com', full_contract)
        self.assertEqual(1, len(captured))
        self.assertTrue(captured[0].worklog_written)
        self.assertTrue(captured[0].logged_out)

        # 3. Negative checks: 500 on canary ticket, 200 leak on non-canary ticket, or wrong account all FAIL!
        for bad_kw in (
            {'ticket_read_status': 500},
            {'non_canary_status': 200},
            {'me_account': 'wrong-user@goldtech.example'},
        ):
            with self.subTest(bad_kw=bad_kw), self.assertRaises(ValueError):
                bad_probe = canary.build_http_canary_probe(
                    creds, smoke_factory=lambda o, kw=bad_kw: _CanaryApiSmoke(o, contract=full_contract, **kw),
                )
                bad_probe('https://synthetic-example.onrender.com', full_contract)

    def test_f08_cli_recover_wires_forward_fix_runner_and_rejects_invalid_mode_before_barrier(self):
        smoke = self._complete_initial_release()
        ledger = self.fx['ledger']
        # 1. Invalid mode or missing forward_fix_runner MUST fail BEFORE engaging barrier or suspending Render!
        bad_plan = self.fx['recovery_plan'] | {'mode': 'unsupported-mode'}
        events_before = len(self.timeline)
        with self.assertRaises(ValueError):
            release.cmd_recover(
                ledger, self.fx['manifest'], self.fx['commitment'], self.fx['contract'], bad_plan,
                **self._auth(smoke_factory=smoke),
            )
        self.assertEqual(events_before, len(self.timeline))
        self.assertEqual('not_suspended', self.sim.suspended)

        ff_sha = self.fx['manifest']['source_sha']
        ff_plan = self.fx['recovery_plan'] | {'mode': 'forward-fix', 'forward_fix_sha': ff_sha}
        ff_manifest = self.fx['manifest'] | {
            'recovery_plan_sha256': hashlib.sha256(release.RECOVERY_PREFIX + canonical(ff_plan)).hexdigest(),
        }
        ff_commitment = preflight.validate_manifest(ff_manifest)
        events_before = len(self.timeline)
        with self.assertRaisesRegex(ValueError, 'forward-fix step'):
            release.cmd_recover(
                ledger, ff_manifest, ff_commitment, self.fx['contract'], ff_plan,
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=smoke, forward_fix_runner=None,
            )
        self.assertEqual(events_before, len(self.timeline))
        self.assertEqual('not_suspended', self.sim.suspended)

        # 2. CLI _dispatch_cli for recover with mode=forward-fix wires reviewed build_forward_fix_runner!
        creds_dir = self.root / 'creds'; creds_dir.mkdir(mode=0o700)
        creds_file = creds_dir / 'canary.json'
        creds_file.write_text(json.dumps({
            'account': self.fx['contract']['canary_accounts'][0], 'bearer_token': 'tok-canary',
        }))
        creds_file.chmod(0o600)
        ledger.write('preflight', ledger.read('preflight') | {'commitment': ff_commitment})
        captured_kw = {}
        class _LockCtx:
            def __enter__(self): return self.lock if hasattr(self, 'lock') else _HealthyLock()
            def __exit__(self, *a): return False
        args = SimpleNamespace(
            command='recover', release_approval_comment=11, canary_credentials=creds_file,
        )
        with patch.object(release, '_owner_sql_runner', return_value=self.db.exec_sql), \
                patch.object(release, '_load_release_approval_bundle', return_value=self.fx['github_bundle']), \
                patch.object(release.barrier, 'db_advisory_lock', return_value=_LockCtx()), \
                patch.object(release, 'cmd_recover', side_effect=lambda *a, **kw: captured_kw.update(kw) or {'ok': True}):
            release._dispatch_cli(
                args, ledger, ff_manifest, ff_commitment, self.fx['contract'], ff_plan,
                self.sim, {'PGHOST': self.fx['host']}, 'goldtech-populated-' + 'a' * 32,
            )
        self.assertTrue(callable(captured_kw['forward_fix_runner']))
        self.assertTrue(callable(captured_kw['canary_probe']))
        self.assertIs(True, captured_kw['require_canary_probe'])

        # 3. Execute build_forward_fix_runner directly verifying target-bound migration runner invocation!
        mig_calls = []
        new_mig = '20261213000000_ForwardFix'
        mig_file = self.fx['repo'] / 'src/Goldtech.Api/Data/Migrations' / f'{new_mig}.cs'
        mig_file.write_text('// forward fix')
        import subprocess
        subprocess.run(['git', '-C', str(self.fx['repo']), 'add', '.'], check=True)
        subprocess.run(['git', '-C', str(self.fx['repo']), 'commit', '-qm', 'ff'], check=True)
        new_sha = subprocess.run(
            ['git', '-C', str(self.fx['repo']), 'rev-parse', 'HEAD'], capture_output=True, text=True, check=True,
        ).stdout.strip()
        ff_plan2 = self.fx['recovery_plan'] | {'mode': 'forward-fix', 'forward_fix_sha': new_sha}
        ff_manifest2 = self.fx['manifest'] | {
            'recovery_plan_sha256': hashlib.sha256(release.RECOVERY_PREFIX + canonical(ff_plan2)).hexdigest(),
        }
        def fake_mig(img, env, **kw):
            mig_calls.append((img, kw))
            self.db.migrations.append(new_mig)
        runner = canary.build_forward_fix_runner(
            {'PGHOST': self.fx['host']}, self.db.exec_sql, ff_manifest2, ff_plan2,
            root=self.fx['repo'], migration_runner=fake_mig,
        )
        runner(ff_plan2['recovery_image'], ff_plan2)
        self.assertEqual(1, len(mig_calls))
        self.assertEqual('populated-forward-fix', mig_calls[0][1]['operation'])
        self.assertIn(new_mig, mig_calls[0][1]['expected_after'])

    def test_f08_canary_probe_matches_auth_me_uuid_from_database_and_rejects_mismatch(self):
        uid = '6fb454ac-f9d0-4509-a903-854a779356b2'
        contract = self.fx['contract']
        creds = {'account': contract['canary_accounts'][0], 'bearer_token': 'tok-canary'}

        class _UuidOnlySmoke(_CanaryApiSmoke):
            def call(self, path, expected, **kw):
                if path == '/api/v1/auth/me' and kw.get('headers', {}).get('Authorization') == 'Bearer tok-canary' and not self.logged_out:
                    return ({'Content-Type': 'application/json'}, {'id': self._uid, 'roles': ['Technician']})
                return super().call(path, expected, **kw)

        def make_smoke(returned_uid):
            def factory(origin):
                s = _UuidOnlySmoke(origin, contract=contract)
                s._uid = returned_uid
                return s
            return factory

        probe = canary.build_http_canary_probe(
            creds, smoke_factory=make_smoke(uid), exec_sql=lambda _q: uid + '\n',
        )
        probe('https://goldtech-service-portal.onrender.com', contract)

        bad_probe = canary.build_http_canary_probe(
            creds, smoke_factory=make_smoke('11111111-1111-4111-8111-111111111111'),
            exec_sql=lambda _q: uid + '\n',
        )
        with self.assertRaisesRegex(ValueError, 'does not match designated canary account'):
            bad_probe('https://goldtech-service-portal.onrender.com', contract)

    def test_f07_recovery_grants_fresh_window_after_expired_reengaged_barrier(self):
        ledger, manifest, commitment, contract = (
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
        )
        t0 = datetime(2026, 12, 14, 5, 0, tzinfo=timezone.utc)
        ledger.write('barrier', {
            'state': 'engaged', 'contract_sha256': barrier.contract_digest(contract),
            'target_sha256': contract['target_sha256'], 'service_id': manifest['service'],
            'engaged_at': t0.isoformat(), 'expires_at': (t0 + timedelta(minutes=10)).isoformat(),
            'faulted_at': (t0 + timedelta(minutes=12)).isoformat(),
            'render_suspended': True, 'runtime_blocked': True, 'canary_mode': False,
        })
        t_later = t0 + timedelta(minutes=15)
        engaged_at, expires_at = barrier._prior_barrier_window(
            ledger, barrier.contract_digest(contract), contract, manifest['service'],
            t_later, fresh_recovery_window=True, recovery_duration_seconds=900,
        )
        self.assertEqual(t_later.isoformat(), engaged_at)
        self.assertEqual((t_later + timedelta(seconds=900)).isoformat(), expires_at)


if __name__ == '__main__':
    unittest.main()
