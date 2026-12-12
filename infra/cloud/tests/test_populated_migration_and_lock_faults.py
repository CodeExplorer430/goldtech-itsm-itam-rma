"""Fault-injection and regression tests for F-31 (migration container cleanup) and F-32 (advisory lock liveness)."""
import importlib.util
import io
import json
from pathlib import Path
import re
import subprocess
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from infra.cloud import durable_database
from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_lock
from infra.cloud import populated_recovery as recovery
from infra.cloud import populated_release as release
from infra.cloud.tests._stateful_render_sim import (
    StatefulRenderSimulator,
    TrackedDatabase,
    build_release_fixture,
    make_stateful_smoke,
)


class _FakePsqlProcess:
    """In-memory fake subprocess.Popen for testing AdvisoryLockGuard & keepalive env."""

    def __init__(self, *, acquire_line='t|4242\n', heartbeat_lines=None, exited_after_acquire=False):
        self.acquire_line = acquire_line
        self.heartbeat_lines = list(heartbeat_lines if heartbeat_lines is not None else ['t\n', 't\n'])
        self.exited_after_acquire = exited_after_acquire
        self.returncode = None
        self.written = []
        self.terminated = False
        self.stdin = self
        self.stdout = self
        self._reads = 0

    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc, tb):
        return False

    def write(self, data):
        if self.returncode is not None:
            raise BrokenPipeError('psql closed')
        self.written.append(data)

    def flush(self):
        pass

    def readline(self):
        self._reads += 1
        if self._reads == 1:
            if self.exited_after_acquire:
                self.returncode = 1
            return self.acquire_line
        if self.heartbeat_lines:
            return self.heartbeat_lines.pop(0)
        return ''

    def poll(self):
        return self.returncode

    def terminate(self):
        self.terminated = True
        self.returncode = 0

    def wait(self, timeout=None):
        return 0

    def kill(self):
        self.returncode = -9


class PopulatedMigrationAndLockFaultTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.fx = build_release_fixture(self.root)
        self.owner_env = {
            'PGHOST': self.fx['host'], 'PGPORT': '5432',
            'PGDATABASE': 'goldtech_synthetic', 'PGUSER': 'goldtech_synthetic_owner',
            'PGPASSWORD': 'example-password',
        }

    # --- F-31: Orphaned migration containers ---

    def test_f31_migration_timeout_cleans_named_container_terminates_only_mig_backend_and_reports_history(self):
        cid = 'a' * 64
        commands = []
        captured_app_name = {}
        sql_queries = []
        history_by_case = {
            'not_committed': list(self.fx['expected_migrations']),
            'committed_all_expected': list(self.fx['expected_migrations']) + [self.fx['missing_migration']],
            'partially_committed': list(self.fx['expected_migrations']) + [self.fx['missing_migration']],
        }
        expected_after_by_case = {
            'not_committed': list(self.fx['expected_migrations']) + [self.fx['missing_migration']],
            'committed_all_expected': list(self.fx['expected_migrations']) + [self.fx['missing_migration']],
            'partially_committed': list(self.fx['expected_migrations']) + [self.fx['missing_migration'], '20261212000000_Extra'],
        }

        for expected_state in ('not_committed', 'committed_all_expected', 'partially_committed'):
            with self.subTest(expected_state=expected_state):
                commands.clear()
                sql_queries.clear()
                captured_app_name.clear()

                def fake_run(cmd, **kwargs):
                    commands.append(cmd)
                    if cmd[:2] == ['docker', 'create']:
                        conn = kwargs['env']['ConnectionStrings__Database']
                        match = re.search(r'Application Name=(goldtech-mig-[0-9a-f]{32});', conn)
                        self.assertIsNotNone(match)
                        captured_app_name['value'] = match.group(1)
                        self.assertIn('--name', cmd)
                        self.assertIn(captured_app_name['value'], cmd)
                        self.assertIn('goldtech.operation=populated-migrate', cmd)
                        return subprocess.CompletedProcess(cmd, 0, stdout=(cid + '\n').encode('ascii'))
                    if cmd[:3] == ['docker', 'start', '-a']:
                        raise subprocess.TimeoutExpired(cmd, 300)
                    if cmd[:3] == ['docker', 'rm', '-fv']:
                        return subprocess.CompletedProcess(cmd, 0, stdout=b'')
                    raise AssertionError(f'Unexpected command: {cmd}')

                def fake_sql(query):
                    sql_queries.append(query)
                    if '__EFMigrationsHistory' in query:
                        return json.dumps(history_by_case[expected_state])
                    return ''

                with patch.object(recovery.subprocess, 'run', side_effect=fake_run):
                    with self.assertRaises(ValueError) as ctx:
                        recovery.apply_ef_migration(
                            self.fx['manifest']['candidate_image'], self.owner_env,
                            exec_sql=fake_sql, operation='populated-migrate',
                            expected_before=self.fx['expected_migrations'],
                            expected_after=expected_after_by_case[expected_state],
                            timeout=300,
                        )
                self.assertIn('container_cleaned=True', str(ctx.exception))
                self.assertIn(f'migration_history_state={expected_state}', str(ctx.exception))
                self.assertIn(['docker', 'rm', '-fv', cid], commands)
                # Verify targeted backend termination ONLY targets the migration's unique application_name!
                term_queries = [q for q in sql_queries if 'pg_terminate_backend' in q]
                self.assertEqual(1, len(term_queries))
                self.assertIn(f"application_name = '{captured_app_name['value']}'", term_queries[0])
                self.assertIn("usename = 'goldtech_synthetic_owner'", term_queries[0])

    def test_f31_migration_interrupt_cleans_container_and_terminates_backend(self):
        cid = 'b' * 64
        commands = []
        terminated = []

        def fake_run(cmd, **kwargs):
            commands.append(cmd)
            if cmd[:2] == ['docker', 'create']:
                return subprocess.CompletedProcess(cmd, 0, stdout=(cid + '\n').encode('ascii'))
            if cmd[:3] == ['docker', 'start', '-a']:
                raise KeyboardInterrupt()
            if cmd[:3] == ['docker', 'rm', '-fv']:
                return subprocess.CompletedProcess(cmd, 0, stdout=b'')
            raise AssertionError(f'Unexpected command: {cmd}')

        def fake_sql(query):
            if 'pg_terminate_backend' in query:
                terminated.append(query)
            return ''

        with patch.object(recovery.subprocess, 'run', side_effect=fake_run):
            with self.assertRaises(KeyboardInterrupt):
                recovery.apply_ef_migration(
                    self.fx['manifest']['candidate_image'], self.owner_env, exec_sql=fake_sql,
                )
        self.assertIn(['docker', 'rm', '-fv', cid], commands)
        self.assertEqual(1, len(terminated))
        self.assertRegex(terminated[0], r"application_name = 'goldtech-mig-[0-9a-f]{32}'")

    def test_f31_cmd_migrate_timeout_clears_migration_session_so_reengage_succeeds(self):
        timeline = []
        db = TrackedDatabase(self.fx['expected_migrations'], timeline)
        sim = StatefulRenderSimulator(self.fx['manifest'], self.fx['host'], db, timeline)
        svc, _ = sim.service(self.fx['manifest']['service'])
        render_inv = {
            'service': svc, 'environment': sim.environment(self.fx['manifest']['service']),
            'deployments': sim.current(self.fx['manifest']['service']),
            'inventory': {'deployments_complete': True, 'domains_complete': True, 'domains': [],
                          'environment_groups_complete': True, 'linked_environment_groups': [],
                          'secret_files_complete': True, 'secret_files': []},
        }
        release.cmd_preflight(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'],
            self.fx['contract'], self.fx['recovery_plan'],
            provider=self.fx['provider'], render_inventory=render_inv,
            github_bundle=self.fx['github_bundle'], exec_sql=db.exec_sql,
            owner_env={'PGHOST': self.fx['host']}, root=self.fx['repo'],
            image_verifier=lambda img, sha: self.fx['image_config'], main_verifier=lambda s, t: None,
        )
        release.cmd_backup(
            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
            render=sim, exec_sql=db.exec_sql, owner_env={'PGHOST': self.fx['host']},
            provider=self.fx['provider'], archive_path=self.root / 'pre.dump.gpg',
            key_path=self.root / 'rec.key', capturer=lambda *a, **k: 'f' * 64,
            restore_verifier=lambda *a, **k: {'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True},
        )
        cid = 'c' * 64

        def fake_run(cmd, **kwargs):
            if cmd[:2] == ['docker', 'create']:
                conn = kwargs['env']['ConnectionStrings__Database']
                app = re.search(r'Application Name=(goldtech-mig-[0-9a-f]{32});', conn).group(1)
                db.active_migration_app = app
                db.non_operator_sessions = 1
                return subprocess.CompletedProcess(cmd, 0, stdout=(cid + '\n').encode('ascii'))
            if cmd[:3] == ['docker', 'start', '-a']:
                raise subprocess.TimeoutExpired(cmd, 300)
            if cmd[:3] == ['docker', 'rm', '-fv']:
                return subprocess.CompletedProcess(cmd, 0, stdout=b'')
            raise AssertionError(f'Unexpected command: {cmd}')

        with patch.object(recovery.subprocess, 'run', side_effect=fake_run):
            with self.assertRaisesRegex(ValueError, 'timed out'):
                release.cmd_migrate(
                    self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                    render=sim, exec_sql=db.exec_sql, owner_env=self.owner_env, root=self.fx['repo'],
                )
        # Migration backend was terminated cleanly, so reengage_barrier succeeded with non_operator_sessions == 0!
        self.assertEqual(0, db.non_operator_sessions)
        self.assertEqual(1, len(db.terminated_apps))
        self.assertEqual('engaged', self.fx['ledger'].read('barrier')['state'])
        self.assertEqual('suspended', sim.suspended)

    def test_f31_neon_operations_migrate_uses_named_container_and_cleans_up_on_timeout(self):
        spec = importlib.util.spec_from_file_location(
            'neon_ops_f31', Path(__file__).parents[1] / 'neon-operations.py',
        )
        ops = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(ops)
        cid = 'd' * 64
        commands = []
        term_sql = []

        def fake_run(cmd, label, **kwargs):
            commands.append(cmd)
            if cmd[:2] == ['docker', 'create']:
                self.assertIn('goldtech.operation=neon-rehearsal-migrate', cmd)
                return (cid + '\n').encode('ascii')
            if cmd[:3] == ['docker', 'start', '-a']:
                raise ops.RehearsalError('EF migration and runtime grants failed')
            if cmd[:3] == ['docker', 'rm', '-fv']:
                return b''
            return b''

        def fake_sql(cfg, query, label=''):
            term_sql.append(query)
            return ''

        args = SimpleNamespace(image=self.fx['manifest']['candidate_image'], dll=None)
        with patch.object(ops, 'run', side_effect=fake_run), patch.object(ops, 'sql', side_effect=fake_sql):
            with self.assertRaises(ops.RehearsalError):
                ops.migrate(args, self.owner_env)
        self.assertIn(['docker', 'rm', '-fv', cid], commands)
        self.assertEqual(1, len(term_sql))
        self.assertRegex(term_sql[0], r"application_name = 'goldtech-mig-[0-9a-f]{32}'")

    # --- F-32: Advisory lock keepalives & fail-closed liveness ---

    def test_f32_advisory_lock_sets_keepalives_and_verifies_heartbeat_and_pg_locks(self):
        captured_envs = []

        def fake_popen(cmd, **kwargs):
            captured_envs.append(kwargs['env'])
            return _FakePsqlProcess(acquire_line='t|7788\n', heartbeat_lines=['t\n'])

        exec_queries = []

        def fake_exec_sql(query):
            exec_queries.append(query)
            return 't'

        session_app = 'goldtech-populated-' + 'a' * 32
        with patch.object(barrier.backup, '_postgres_tools', return_value={'psql': '/usr/bin/psql'}), \
                patch.object(populated_lock.subprocess, 'Popen', side_effect=fake_popen):
            with barrier.db_advisory_lock(self.owner_env, session_app_name=session_app,
                                          exec_sql=fake_exec_sql) as guard:
                self.assertEqual(7788, guard.backend_pid)
                self.assertTrue(guard.assert_held())
                self.assertEqual(1, len(exec_queries))
                self.assertIn('pg_locks', exec_queries[0])
                self.assertIn('pid = 7788', exec_queries[0])
        # Verify libpq TCP keepalives on populated_barrier.db_advisory_lock!
        for k, v in populated_lock.KEEPALIVE_ENV.items():
            self.assertEqual(v, captured_envs[0][k])

        # Also verify durable_database.lock configures the exact same TCP keepalives & yields guard!
        captured_envs.clear()
        with patch.object(populated_lock.subprocess, 'Popen', side_effect=fake_popen):
            with durable_database.lock(self.owner_env) as durable_guard:
                self.assertTrue(durable_guard.assert_held())
        for k, v in populated_lock.KEEPALIVE_ENV.items():
            self.assertEqual(v, captured_envs[0][k])

    def test_f32_advisory_lock_drop_aborts_before_mutation_without_reconnecting(self):
        session_app = 'goldtech-populated-' + 'b' * 32

        # Case 1: psql process exited silently between steps
        with self.subTest(case='process_exited'):
            proc = _FakePsqlProcess(acquire_line='t|1111\n', exited_after_acquire=True)
            with patch.object(barrier.backup, '_postgres_tools', return_value={'psql': '/usr/bin/psql'}), \
                    patch.object(populated_lock.subprocess, 'Popen', return_value=proc) as popen_mock:
                with barrier.db_advisory_lock(self.owner_env, session_app_name=session_app) as guard:
                    with self.assertRaisesRegex(ValueError, 'advisory lock'):
                        guard.assert_held()
                # Never attempted to reconnect!
                self.assertEqual(1, popen_mock.call_count)

        # Case 2: pg_locks ownership missing (lock lost on server)
        with self.subTest(case='pg_locks_missing'):
            proc = _FakePsqlProcess(acquire_line='t|2222\n', heartbeat_lines=['f\n'])
            with patch.object(barrier.backup, '_postgres_tools', return_value={'psql': '/usr/bin/psql'}), \
                    patch.object(populated_lock.subprocess, 'Popen', return_value=proc) as popen_mock:
                with barrier.db_advisory_lock(self.owner_env, session_app_name=session_app) as guard:
                    with self.assertRaisesRegex(ValueError, 'pg_locks'):
                        guard.assert_held()
                    # Subsequent calls remain permanently lost (never reconnect!)
                    with self.assertRaisesRegex(ValueError, 'closed or lost'):
                        guard.assert_held()
                self.assertEqual(1, popen_mock.call_count)

        # Case 3: cmd_deploy aborts BEFORE any DB unlock or Render mutation when lock guard fails!
        with self.subTest(case='cmd_deploy_aborts_before_mutation'):
            timeline = []
            db = TrackedDatabase(self.fx['expected_migrations'], timeline)
            sim = StatefulRenderSimulator(self.fx['manifest'], self.fx['host'], db, timeline)
            svc, _ = sim.service(self.fx['manifest']['service'])
            render_inv = {
                'service': svc, 'environment': sim.environment(self.fx['manifest']['service']),
                'deployments': sim.current(self.fx['manifest']['service']),
                'inventory': {'deployments_complete': True, 'domains_complete': True, 'domains': [],
                              'environment_groups_complete': True, 'linked_environment_groups': [],
                              'secret_files_complete': True, 'secret_files': []},
            }
            release.cmd_preflight(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'],
                self.fx['contract'], self.fx['recovery_plan'],
                provider=self.fx['provider'], render_inventory=render_inv,
                github_bundle=self.fx['github_bundle'], exec_sql=db.exec_sql,
                owner_env={'PGHOST': self.fx['host']}, root=self.fx['repo'],
                image_verifier=lambda img, sha: self.fx['image_config'], main_verifier=lambda s, t: None,
            )
            release.cmd_backup(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=sim, exec_sql=db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                provider=self.fx['provider'], archive_path=self.root / 'pre.dump.gpg',
                key_path=self.root / 'rec.key', capturer=lambda *a, **k: 'f' * 64,
                restore_verifier=lambda *a, **k: {'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True},
            )
            def ok_mig(img, env):
                db.migrations.append(self.fx['missing_migration'])
                db.extra_cols = True
            release.cmd_migrate(
                self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                render=sim, exec_sql=db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                root=self.fx['repo'], migrate_runner=ok_mig,
            )
            dead_proc = _FakePsqlProcess(acquire_line='t|3333\n', exited_after_acquire=True)
            with patch.object(barrier.backup, '_postgres_tools', return_value={'psql': '/usr/bin/psql'}), \
                    patch.object(populated_lock.subprocess, 'Popen', return_value=dead_proc):
                with barrier.db_advisory_lock(self.owner_env, session_app_name=session_app) as dead_guard:
                    events_before = len(timeline)
                    with self.assertRaisesRegex(ValueError, 'advisory lock'):
                        release.cmd_deploy(
                            self.fx['ledger'], self.fx['manifest'], self.fx['commitment'], self.fx['contract'],
                            render=sim, exec_sql=db.exec_sql, owner_env={'PGHOST': self.fx['host']},
                            smoke_factory=make_stateful_smoke(sim, db), lock_guard=dead_guard,
                        )
                    # Zero Render API mutations and zero DB unlocks occurred!
                    self.assertEqual(events_before, len(timeline))
                    self.assertEqual(0, sim.deploy_counter)
                    self.assertFalse(db.runtime_can_login)


if __name__ == '__main__':
    unittest.main()
