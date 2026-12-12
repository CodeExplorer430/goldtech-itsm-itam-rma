"""Stateful Render simulator regression & fault-injection tests for F-01, F-09, and F-13."""
from datetime import datetime, timedelta, timezone
from pathlib import Path
import tempfile
import unittest

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_release as release
from infra.cloud.render_release import STRICT_CSP, validate_ingress_headers
from infra.cloud.tests._stateful_render_sim import (
    StatefulRenderSimulator,
    TrackedDatabase,
    build_release_fixture,
    make_stateful_smoke,
)


class _HealthyLockGuard:
    def __init__(self):
        self.calls = 0

    def assert_held(self, *, exec_sql=None):
        self.calls += 1
        return True


class PopulatedStateMachineFaultTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.fx = build_release_fixture(self.root)
        self.timeline = []
        self.db = TrackedDatabase(self.fx['expected_migrations'], self.timeline)
        self.sim = StatefulRenderSimulator(self.fx['manifest'], self.fx['host'], self.db, self.timeline)
        self.lock_guard = _HealthyLockGuard()

    def _auth_kwargs(self, **overrides):
        return {
            'render': self.sim, 'exec_sql': self.db.exec_sql, 'owner_env': {'PGHOST': self.fx['host']},
            'lock_guard': self.lock_guard, 'auth_bundle': self.fx['github_bundle'],
            'main_verifier': lambda sha, tok: None,
            'image_verifier': lambda img, sha: self.fx['image_config'],
            'require_fresh_auth': True,
        } | overrides

    def _deploy(self, **kwargs):
        base = {'render': self.sim, 'exec_sql': self.db.exec_sql, 'owner_env': {'PGHOST': self.fx['host']}}
        return release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **(base | kwargs),
        )

    def _run_through_migrate(self):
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
            image_verifier=lambda img, sha: self.fx['image_config'],
            main_verifier=lambda sha, tok: None,
        )
        release.cmd_backup(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            provider=self.fx['provider'], archive_path=self.root / 'pre.dump.gpg',
            key_path=self.root / 'rec.key', capturer=lambda *a, **k: 'f' * 64,
            restore_verifier=lambda *a, **k: {'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True},
            **self._auth_kwargs(),
        )

        def apply_mig(image, env):
            self.db.migrations.append(self.fx['missing_migration'])
            self.db.extra_cols = True

        release.cmd_migrate(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            root=self.fx['repo'], migrate_runner=apply_mig, **self._auth_kwargs(),
        )

    # --- F-01: Two-stage zero-deadlock deploy & strict unlock invariant ---

    def test_f01_two_stage_deploy_never_unlocks_db_before_candidate_closed_verified(self):
        self._run_through_migrate()
        smoke = make_stateful_smoke(self.sim, self.db)
        dp = self._deploy(**self._auth_kwargs(smoke_factory=smoke))
        resumes = [s for ev, s in self.timeline if ev == 'render_resume']
        self.assertEqual(1, len(resumes))
        self.assertEqual(self.fx['manifest']['current_image'], resumes[0]['live_image'])
        self.assertFalse(resumes[0]['runtime_can_login'])
        self.assertFalse(resumes[0]['runtime_has_connect'])
        self.assertNotEqual(dp['closed_deploy_id'], dp['deploy_id'])
        self.assertEqual('canary', self.sim.live_container_env['MaintenanceBarrier__Mode'])
        self.assertEqual(dp['canary_expires_at'], self.sim.live_container_env['MaintenanceBarrier__ExpiresAt'])
        self.assertEqual(self.fx['manifest']['candidate_image'], self.sim.live_container_image)
        release.cmd_verify(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **self._auth_kwargs(smoke_factory=smoke),
        )
        done = release.cmd_complete(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            **self._auth_kwargs(smoke_factory=smoke),
        )
        self.assertEqual('released', done['barrier_state'])
        self.assertNotIn('MaintenanceBarrier__Mode', self.sim.live_container_env)
        self.assertNotEqual(dp['deploy_id'], done['deploy_id'])
        self.sim.assert_zero_unsafe_unlock_invariant(self.fx['manifest']['candidate_image'])
        self.assertGreaterEqual(self.lock_guard.calls, 5)

    def test_f01_invariant_detector_explicitly_fails_if_db_unlocked_with_old_image(self):
        # Prove the invariant detector itself fails loudly if the old bug ever returns.
        self.timeline.append(('db_unlock', {
            'runtime_can_login': True, 'runtime_has_connect': True,
            'live_image': self.fx['manifest']['current_image'],
            'live_mode': None, 'suspended': 'suspended',
        }))
        with self.assertRaisesRegex(AssertionError, 'F-01 VIOLATION'):
            self.sim.assert_zero_unsafe_unlock_invariant(self.fx['manifest']['candidate_image'])

    def test_f01_closed_edge_failure_keeps_db_locked_and_never_unlocks(self):
        self._run_through_migrate()
        bad_closed_smoke = make_stateful_smoke(self.sim, self.db, fail_closed_ready=True)
        with self.assertRaises(ValueError):
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=bad_closed_smoke, lock_guard=self.lock_guard,
            )
        # DB must NEVER have been unlocked at all!
        unlocks = [ev for ev, _ in self.timeline if ev == 'db_unlock']
        self.assertEqual([], unlocks)
        self.assertFalse(self.db.runtime_can_login)
        self.assertEqual('suspended', self.sim.suspended)
        self.assertEqual('engaged', self.fx['ledger'].read('barrier')['state'])

    def test_f01_strict_csp_and_permissions_policy_validated(self):
        good = {
            'Strict-Transport-Security': 'max-age=31536000',
            'X-Content-Type-Options': 'nosniff',
            'Referrer-Policy': 'no-referrer',
            'Cache-Control': 'no-store',
            'Content-Security-Policy': STRICT_CSP,
            'Permissions-Policy': 'camera=(), microphone=(), geolocation=()',
        }
        validate_ingress_headers(good, require_strict_csp=True)
        for bad in (
            good | {'Content-Security-Policy': "default-src 'self' 'unsafe-inline'; frame-ancestors 'none'"},
            good | {'Content-Security-Policy': "frame-ancestors 'none'"},
            {k: v for k, v in good.items() if k != 'Permissions-Policy'},
            good | {'Permissions-Policy': 'camera=()'},
        ):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                validate_ingress_headers(bad, require_strict_csp=True)

    # --- F-09: Environment drift & retry correctness ---

    def test_f09_first_deploy_records_immutable_commitment_before_render_mutation(self):
        self._run_through_migrate()
        smoke = make_stateful_smoke(self.sim, self.db)
        release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
            smoke_factory=smoke,
        )
        for phase_name, expected_mode in (('populated-closed-operation', 'closed'), ('populated-operation', 'canary')):
            rec = self.fx['ledger'].read(phase_name)
            for field in ('service_id', 'image', 'phase', 'env_sha256', 'barrier_mode',
                          'canary_expires_at', 'operation_id', 'previous_ids'):
                self.assertIn(field, rec)
            self.assertEqual(expected_mode, rec['barrier_mode'])
            self.assertEqual(self.fx['manifest']['candidate_image'], rec['image'])
        self.assertIsNone(self.fx['ledger'].read('populated-closed-operation')['canary_expires_at'])
        self.assertIsNotNone(self.fx['ledger'].read('populated-operation')['canary_expires_at'])

    def test_f09_retry_before_request_reuses_persisted_canary_expiry(self):
        self._run_through_migrate()
        smoke = make_stateful_smoke(self.sim, self.db)
        self.sim.fail_on_put_env = True
        with self.assertRaises(ValueError):
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=smoke,
            )
        plan_first = self.fx['ledger'].read('populated-plan')
        self.sim.fail_on_put_env = False
        # Retry with a different duration must STILL reuse persisted canary_expires_at!
        dp = release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
            canary_duration_seconds=600, smoke_factory=smoke,
        )
        self.assertEqual(plan_first['canary_expires_at'], dp['canary_expires_at'])
        self.assertEqual(plan_first['canary_expires_at'], self.sim.live_container_env['MaintenanceBarrier__ExpiresAt'])
        self.sim.assert_zero_unsafe_unlock_invariant(self.fx['manifest']['candidate_image'])

    def test_f09_retry_after_request_reconciles_existing_deploy_without_duplicate(self):
        self._run_through_migrate()
        smoke = make_stateful_smoke(self.sim, self.db)
        # Drop response AFTER Render created Stage 1 closed deploy (requested=True, no deploy_id in ledger).
        self.sim.fail_on_deploy_post = 'drop_after_create'
        with self.assertRaises(ValueError):
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=smoke,
            )
        closed_op = self.fx['ledger'].read('populated-closed-operation')
        self.assertTrue(closed_op.get('requested'))
        self.assertNotIn('deploy_id', closed_op)
        deploys_before_retry = self.sim.deploy_counter
        self.assertEqual(1, deploys_before_retry)
        # Retry reconciles dep-sim001 for Stage 1 (no duplicate closed deploy!) and creates ONLY Stage 2 (dep-sim002).
        self.sim.fail_on_deploy_post = None
        dp = release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
            smoke_factory=smoke,
        )
        self.assertEqual('dep-sim001', dp['closed_deploy_id'])
        self.assertEqual('dep-sim002', dp['deploy_id'])
        self.assertEqual(2, self.sim.deploy_counter)
        self.sim.assert_zero_unsafe_unlock_invariant(self.fx['manifest']['candidate_image'])

    def test_f09_retry_after_deploy_id_persistence_resumes_and_completes(self):
        self._run_through_migrate()
        fail_canary = make_stateful_smoke(self.sim, self.db, fail_canary_edge=True)
        with self.assertRaises(ValueError):
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=fail_canary,
            )
        canary_op = self.fx['ledger'].read('populated-operation')
        self.assertEqual('dep-sim002', canary_op['deploy_id'])
        deploys_before_retry = self.sim.deploy_counter
        # Retry with healthy smoke resumes dep-sim002 without creating a 3rd deploy!
        ok_smoke = make_stateful_smoke(self.sim, self.db)
        dp = release.cmd_deploy(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
            smoke_factory=ok_smoke,
        )
        self.assertEqual('dep-sim002', dp['deploy_id'])
        self.assertEqual(deploys_before_retry, self.sim.deploy_counter)
        self.sim.assert_zero_unsafe_unlock_invariant(self.fx['manifest']['candidate_image'])

    def test_f09_env_drift_concurrent_deploy_unknown_outcome_and_expiry_mismatch_fail_closed(self):
        # 1. Unknown request outcome (POST /deploys errored before creation after requested=True)
        with self.subTest(case='unknown_outcome'):
            self.setUp()
            self._run_through_migrate()
            smoke = make_stateful_smoke(self.sim, self.db)
            self.sim.fail_on_deploy_post = 'error_before_create'
            with self.assertRaises(ValueError):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=smoke,
                )
            self.sim.fail_on_deploy_post = None
            with self.assertRaisesRegex(ValueError, 'unknown outcome'):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=smoke,
                )
            self.assertFalse(self.db.runtime_can_login)

        # 2. Env drift after deploy_id persisted
        with self.subTest(case='env_drift'):
            self.setUp()
            self._run_through_migrate()
            with self.assertRaises(ValueError):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db, fail_canary_edge=True),
                )
            # External operator mutates Render configured_env before retry!
            self.sim.configured_env['EXTRA_DRIFT'] = 'injected'
            unlocks_before = sum(1 for ev, _ in self.timeline if ev == 'db_unlock')
            with self.assertRaisesRegex(ValueError, 'environment drift'):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db),
                )
            # Must fail BEFORE unlocking DB!
            self.assertEqual(unlocks_before, sum(1 for ev, _ in self.timeline if ev == 'db_unlock'))

        # 3. Concurrent deploy injected externally
        with self.subTest(case='concurrent_deploy'):
            self.setUp()
            self._run_through_migrate()
            self.sim.fail_on_put_env = True
            with self.assertRaises(ValueError):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db),
                )
            self.sim.fail_on_put_env = False
            self.sim.inject_concurrent_deploy()
            with self.assertRaisesRegex(ValueError, 'Concurrent Render deployments'):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db),
                )
            self.assertFalse(self.db.runtime_can_login)

        # 4. Canary expiry mismatch on retry
        with self.subTest(case='canary_expiry_mismatch'):
            self.setUp()
            self._run_through_migrate()
            self.sim.fail_on_put_env = True
            with self.assertRaises(ValueError):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db),
                )
            self.sim.fail_on_put_env = False
            different_exp = (datetime.now(timezone.utc) + timedelta(seconds=120)).isoformat()
            with self.assertRaisesRegex(ValueError, 'Canary expiry mismatch'):
                release.cmd_deploy(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    canary_expires_at=different_exp, smoke_factory=make_stateful_smoke(self.sim, self.db),
                )

    # --- F-13: Preflight TOCTOU revalidation & explicit faulted / containment_failed state ---

    def test_f13_toctou_revalidation_blocks_revoked_approval_advanced_main_and_ai_drift(self):
        self._run_through_migrate()
        smoke = make_stateful_smoke(self.sim, self.db)

        revoked_bundle = dict(self.fx['github_bundle']) | {
            'issue_comments': [{
                'id': 99, 'user': {'login': preflight.OWNER},
                'created_at': '2026-12-12T04:30:00Z', 'updated_at': '2026-12-12T04:30:00Z',
                'body': 'HOLD release',
            }],
        }
        with self.assertRaisesRegex(ValueError, 'renewed release approval'):
            self._deploy(**self._auth_kwargs(smoke_factory=smoke, auth_bundle=revoked_bundle))

        with self.assertRaisesRegex(ValueError, 'current main'):
            self._deploy(**self._auth_kwargs(
                smoke_factory=smoke,
                main_verifier=lambda s, t: (_ for _ in ()).throw(ValueError('source_sha is not exact current main')),
            ))

        self.sim.configured_env['Ai__Enabled'] = 'true'
        with self.assertRaisesRegex(ValueError, 'base environment drifted'):
            self._deploy(**self._auth_kwargs(smoke_factory=smoke))
        self.sim.configured_env['Ai__Enabled'] = 'false'

        self.sim.custom_domains.append({'id': 'cdm-evil'})
        with self.assertRaisesRegex(ValueError, 'Custom domains'):
            self._deploy(**self._auth_kwargs(smoke_factory=smoke))

    def test_f13_containment_fault_paths_and_containment_failed_state(self):
        # 1. Failed open-edge in cmd_complete leaves explicit 'faulted' (NOT orphaned 'canary'!)
        with self.subTest(case='open_edge_failure_faulted'):
            self.setUp()
            self._run_through_migrate()
            ok_smoke = make_stateful_smoke(self.sim, self.db)
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            release.cmd_verify(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            with self.assertRaisesRegex(ValueError, 'open edge failure'):
                release.cmd_complete(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db, fail_open_edge=True),
                )
            bar = self.fx['ledger'].read('barrier')
            self.assertEqual('faulted', bar['state'])
            self.assertEqual('contained', bar['containment_outcome'])
            self.assertIn('open edge failure', bar['root_error'])
            self.assertFalse(self.db.runtime_can_login)
            self.assertEqual('suspended', self.sim.suspended)
            # Neither allow_canary=False nor allow_canary=True accepts 'faulted'!
            for allow in (False, True):
                with self.assertRaises(ValueError):
                    barrier.verify_barrier(
                        self.fx['ledger'], self.sim, self.db.exec_sql,
                        self.fx['contract'], self.fx['manifest'], allow_canary=allow,
                    )

        # 2. Failed Render suspend during cmd_complete fault -> NEVER swallowed, records containment_failed!
        with self.subTest(case='render_suspend_failure_containment_failed'):
            self.setUp()
            self._run_through_migrate()
            ok_smoke = make_stateful_smoke(self.sim, self.db)
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            release.cmd_verify(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            self.sim.fail_on_suspend = True
            with self.assertRaises(barrier.ContainmentError) as ctx:
                release.cmd_complete(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db, fail_open_edge=True),
                )
            self.assertIn('CRITICAL', str(ctx.exception))
            # DB lock STILL succeeded even though Render suspend failed!
            self.assertFalse(self.db.runtime_can_login)
            bar = self.fx['ledger'].read('barrier')
            self.assertEqual('containment_failed', bar['state'])
            self.assertEqual('render_suspend_failed', bar['containment_outcome'])
            self.assertTrue(bar['db_lock_ok'])
            self.assertFalse(bar['render_suspend_ok'])
            self.assertIn('open edge failure', bar['root_error'])

        # 3. Failed DB lock during containment -> STILL suspends Render, records containment_failed!
        with self.subTest(case='db_lock_failure_containment_failed'):
            self.setUp()
            self._run_through_migrate()
            ok_smoke = make_stateful_smoke(self.sim, self.db)
            release.cmd_deploy(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            release.cmd_verify(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                smoke_factory=ok_smoke,
            )
            self.db.fail_on_lock = True
            with self.assertRaises(barrier.ContainmentError):
                release.cmd_complete(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=self.sim, exec_sql=self.db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                    smoke_factory=make_stateful_smoke(self.sim, self.db, fail_open_edge=True),
                )
            # Render suspend STILL ran!
            self.assertEqual('suspended', self.sim.suspended)
            bar = self.fx['ledger'].read('barrier')
            self.assertEqual('containment_failed', bar['state'])
            self.assertEqual('db_lock_failed', bar['containment_outcome'])
            self.assertFalse(bar['db_lock_ok'])
            self.assertTrue(bar['render_suspend_ok'])


if __name__ == '__main__':
    unittest.main()
