from contextlib import nullcontext
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_rehearsal as rehearsal
from infra.cloud import populated_release as release
from infra.cloud import populated_restore as restore
from infra.cloud.durable_evidence import Ledger, canonical


class FakeRehearsalDb:
    def __init__(self, expected_migrations):
        self.migrations = list(expected_migrations)
        self.runtime_can_login = True
        self.runtime_has_connect = True
        self.public_has_connect = False
        self.extra_cols = False
        self.post_cutover_inserted = False
        self.grant_drifted = False

    def exec_sql(self, query):
        if 'ALTER ROLE goldtech_runtime NOLOGIN' in query:
            self.runtime_can_login = False
            self.runtime_has_connect = False
            self.public_has_connect = False
            return ''
        if 'ALTER ROLE goldtech_runtime LOGIN' in query:
            self.runtime_can_login = True
            self.runtime_has_connect = True
            self.public_has_connect = False
            return ''
        if 'runtime_can_login' in query:
            return json.dumps({
                'runtime_can_login': self.runtime_can_login,
                'runtime_has_connect': self.runtime_has_connect,
                'public_has_connect': self.public_has_connect,
                'non_operator_sessions': 0,
                'prepared_xacts': 0,
                'unexpected_login_connectors': 0,
            })
        if 'INSERT INTO public."Events"' in query:
            if '99' in query:
                self.post_cutover_inserted = True
            return ''
        if 'WHERE "Id" = 99' in query:
            return '1' if self.post_cutover_inserted else '0'
        if 'pg_attribute' in query:
            return json.dumps([
                {'name': t, 'owner': restore.OWNER,
                 'columns': ['Id', 'Name'] + (['Department'] if self.extra_cols and t == 'Tickets' else [])}
                for t in restore.REQUIRED_TABLES
            ])
        if 'row_count' in query:
            return json.dumps({'row_count': 3, 'sha256': '3' * 64})
        if "c.relkind = 'S'" in query:
            return json.dumps(list(restore.REQUIRED_SEQUENCES))
        if 'last_value' in query:
            return json.dumps({'last_value': 85, 'is_called': True})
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
                'audit_tables_append_only': not self.grant_drifted, 'operations_schema_hardened': True,
            })
        return json.dumps([{'name': 'Tickets', 'owner': restore.OWNER}])


class PopulatedRehearsalTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        root = Path(self.tmp.name)
        self.state = root / 'rehearsal'; self.state.mkdir(mode=0o700)
        self.key = root / 'key'; self.key.write_bytes(b'k' * 32); self.key.chmod(0o600)
        self.ledger = Ledger(self.state, self.key)
        self.manifest = {
            'version': 1, 'nonce': '0123456789abcdef' * 4,
            'project': 'project-example-1234', 'branch': 'br-staging-example-1234',
            'parent_branch': 'br-parent-example-1234', 'database': 'goldtech_synthetic',
            'workspace': 'tea-example123', 'service': 'srv-example123', 'current_deploy': 'dep-example123',
            'source_sha': 'a' * 40, 'reviewed_head': 'b' * 40, 'reviewed_pr': 139,
            'current_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64,
            'candidate_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64,
            'image_config_digest': 'sha256:' + 'e' * 64,
            'expected_migrations': list(rehearsal.BASELINE_MIGRATIONS),
            'rehearsal_sha256': 'f' * 64, 'image_scan_sha256': '1' * 64,
            'dependency_scan_sha256': '2' * 64, 'barrier_contract_sha256': '3' * 64,
            'recovery_plan_sha256': '4' * 64,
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
            'mode': 'compatible-image', 'incompatible_image': self.manifest['current_image'],
            'recovery_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + '7' * 64,
            'recovery_config_digest': 'sha256:' + '8' * 64,
            'forward_fix_sha': None, 'prior_backup_is_zero_loss': False,
            'allow_down_migration': False, 'preserve_migrated_data': True,
            'preserve_post_cutover_records': True, 'schema_compatible': True,
        }
        self.manifest['recovery_plan_sha256'] = hashlib.sha256(
            release.RECOVERY_PREFIX + canonical(self.recovery_plan)
        ).hexdigest()

    def test_disposable_neon_branch_validation_blocks_staging_parent_and_expired(self):
        future = (datetime.now(timezone.utc) + timedelta(hours=2)).isoformat()
        past = (datetime.now(timezone.utc) - timedelta(hours=1)).isoformat()
        good = {
            'id': 'br-rehearsal-1234', 'parent_id': self.manifest['branch'],
            'name': 'goldtech-populated-rehearsal-01', 'default': False,
            'current_state': 'ready', 'expires_at': future,
        }
        rehearsal.validate_disposable_neon_branch(good, self.manifest)
        for bad in (
            good | {'id': self.manifest['branch']},
            good | {'id': self.manifest['parent_branch']},
            good | {'parent_id': self.manifest['parent_branch']},
            good | {'default': True},
            good | {'name': 'wrong-prefix'},
            good | {'expires_at': past},
            good | {'expires_at': None},
            good | {'current_state': 'init'},
        ):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                rehearsal.validate_disposable_neon_branch(bad, self.manifest)

    def test_rehearsal_pipeline_produces_verifiable_signed_envelope(self):
        db = FakeRehearsalDb(self.manifest['expected_migrations'])

        def apply_bad():
            raise ValueError('Injected migration SQL failure')

        def apply_missing():
            db.migrations.append(rehearsal.MISSING_MIGRATION)
            db.extra_cols = True

        with patch.object(
            restore, 'verify_restore',
            return_value={'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True},
        ):
            proof = rehearsal._run_rehearsal_pipeline(
                self.ledger, self.manifest, self.contract, self.recovery_plan,
                mode='neon-branch', executed_image=self.manifest['candidate_image'],
                exec_sql=db.exec_sql,
                dump_fn=lambda: (b'PGDMP\x01synthetic', b'CREATE ROLE goldtech_runtime;\n'),
                runtime_connect_probe=lambda: False,
                apply_missing_migration=apply_missing,
                apply_bad_migration=apply_bad,
                inject_grant_drift=lambda: setattr(db, 'grant_drifted', True),
                repair_grant_drift=lambda: setattr(db, 'grant_drifted', False),
            )
        for check in preflight.REHEARSAL_CHECKS:
            self.assertTrue(proof[check], f'Expected {check}=True')
        artifact_sha = hashlib.sha256((self.state / 'populated-rehearsal.json').read_bytes()).hexdigest()
        updated_manifest = self.manifest | {'rehearsal_sha256': artifact_sha}
        verified = preflight.verify_rehearsal_envelope(self.ledger, updated_manifest, require_neon_mode=True)
        self.assertEqual(proof, verified)

    def test_rehearsal_pipeline_rejects_leaky_barrier(self):
        db = FakeRehearsalDb(self.manifest['expected_migrations'])
        with self.assertRaises(ValueError):
            rehearsal._run_rehearsal_pipeline(
                self.ledger, self.manifest, self.contract, self.recovery_plan,
                mode='local-pg18', executed_image='local-pg18-sql',
                exec_sql=db.exec_sql,
                dump_fn=lambda: (b'PGDMP\x01synthetic', b'CREATE ROLE goldtech_runtime;\n'),
                runtime_connect_probe=lambda: True,
                apply_missing_migration=lambda: None,
                apply_bad_migration=lambda: None,
                inject_grant_drift=lambda: None,
                repair_grant_drift=lambda: None,
            )

    def test_local_rehearsal_always_removes_source_container_on_failure(self):
        fake_id = 'b' * 64
        cleaned = []
        with patch.object(rehearsal, '_start_local_pg18', return_value=(fake_id, 'lbl', 'nonce')), \
                patch.object(rehearsal, '_run_rehearsal_pipeline', side_effect=ValueError('boom')), \
                patch.object(rehearsal, '_cleanup_container', side_effect=lambda *a: cleaned.append(a)):
            with self.assertRaises(ValueError):
                rehearsal.run_local_pg18_rehearsal(self.ledger, self.manifest, self.contract, self.recovery_plan)
        self.assertEqual([(fake_id, 'lbl', 'nonce')], cleaned)

    def test_neon_rehearsal_supports_multiple_migrations_and_identity_events(self):
        migrations = list(self.manifest['expected_migrations'])
        missing = [
            '20261211003500_PracticalWorkflowAlignment',
            '20261211082847_HonestDiagnosisProvenance',
        ]
        sql_calls = []
        state = {'login': True, 'connect': True, 'grant_drifted': False, 'next_id': 228, 'ids': set()}

        def fake_exec_sql(query):
            sql_calls.append(query)
            if 'pg_advisory_lock' in query:
                return 't'
            if 'pg_advisory_unlock' in query:
                return 't'
            if 'BadCol' in query:
                raise subprocess.CalledProcessError(1, 'psql')
            if 'GRANT DELETE' in query:
                state['grant_drifted'] = True
                return ''
            if 'REVOKE DELETE' in query:
                state['grant_drifted'] = False
                return ''
            if 'ALTER ROLE goldtech_runtime NOLOGIN' in query:
                state['login'] = state['connect'] = False; return ''
            if 'ALTER ROLE goldtech_runtime LOGIN' in query:
                state['login'] = state['connect'] = True; return ''
            if 'runtime_can_login' in query:
                return json.dumps({
                    'runtime_can_login': state['login'], 'runtime_has_connect': state['connect'],
                    'public_has_connect': False, 'non_operator_sessions': 0,
                    'prepared_xacts': 0, 'unexpected_login_connectors': 0,
                })
            if 'NormalizedUserName' in query and 'NormalizedEmail' in query:
                return '10000000-0000-4000-8000-000000000001'
            if 'WITH ins AS (INSERT INTO public."Events"' in query:
                state['next_id'] += 1
                state['ids'].add(state['next_id'])
                return str(state['next_id'])
            if 'SELECT count(*) FROM public."Events" WHERE "Id" =' in query:
                eid = int(query.split('=')[1].strip().rstrip(';'))
                return '1' if eid in state['ids'] else '0'
            if 'pg_attribute' in query:
                return json.dumps([{'name': t, 'owner': restore.OWNER, 'columns': ['Id', 'Name']} for t in restore.REQUIRED_TABLES])
            if 'row_count' in query:
                return json.dumps({'row_count': 3, 'sha256': '3' * 64})
            if "c.relkind = 'S'" in query:
                return json.dumps(list(restore.REQUIRED_SEQUENCES))
            if 'last_value' in query:
                return json.dumps({'last_value': 85, 'is_called': True})
            if 'pg_constraint' in query:
                return json.dumps([{'name': 'PK_Tickets', 'table_name': 'Tickets', 'kind': 'p', 'definition': 'PRIMARY KEY ("Id")'}])
            if '__EFMigrationsHistory' in query and 'MigrationId' in query:
                return json.dumps(migrations)
            if 'goldtech_operations.seed_target' in query and 'CASE' in query:
                return 'goldtech-neon-synthetic-v1/project-example-1234/br-staging-example-1234/goldtech_synthetic'
            if 'database_owner_ok' in query:
                return json.dumps({
                    'database_owner_ok': True, 'objects_owned_by_owner': True,
                    'runtime_attributes_ok': True, 'runtime_not_privileged_member': True,
                    'public_schema_hardened': True, 'migrations_history_readonly': True,
                    'audit_tables_append_only': not state['grant_drifted'], 'operations_schema_hardened': True,
                })
            return json.dumps([{'name': 'Tickets', 'owner': restore.OWNER}])

        def migrate_runner(image, owner_env):
            self.assertEqual(self.manifest['candidate_image'], image)
            migrations.extend(missing)

        future = (datetime.now(timezone.utc) + timedelta(hours=2)).isoformat()
        branch = {'id': 'br-rehearsal-1234', 'parent_id': self.manifest['branch'],
                  'name': 'goldtech-populated-rehearsal-01', 'default': False,
                  'current_state': 'ready', 'expires_at': future}
        orig_run = subprocess.run

        def fake_run(cmd, *args, **kwargs):
            if cmd and str(cmd[0]).endswith('psql'):
                return subprocess.CompletedProcess(cmd, 1)
            return orig_run(cmd, *args, **kwargs)

        with patch.object(rehearsal.barrier, 'db_advisory_lock', return_value=nullcontext()), \
                patch.object(rehearsal.backup, '_postgres_tools', return_value={
                    'pg_dump': '/bin/pg_dump', 'pg_dumpall': '/bin/pg_dumpall', 'psql': '/bin/psql',
                }), \
                patch.object(rehearsal.subprocess, 'run', side_effect=fake_run), \
                patch.object(rehearsal.release, '_owner_sql_runner', return_value=fake_exec_sql), \
                patch.object(rehearsal.release, 'repo_migrations', return_value=list(migrations) + missing), \
                patch.object(restore, 'verify_restore', return_value={
                    'verified': True, 'roles_restored': True, 'ownership_and_acls_restored': True,
                }):
            proof = rehearsal.run_neon_branch_rehearsal(
                self.ledger, self.manifest, self.contract, self.recovery_plan,
                branch=branch, expected_host='ep-rehearsal.test.aws.neon.tech',
                owner_env={'PGHOST': 'ep-rehearsal.test.aws.neon.tech'}, runtime_password='example-runtime-pw',
                migrate_runner=migrate_runner,
                capturer=lambda _env: (b'PGDMP\x01synthetic', b'CREATE ROLE goldtech_runtime;\n'),
            )
        for check in preflight.REHEARSAL_CHECKS:
            self.assertTrue(proof[check], f'Expected {check}=True')
        migrate_record = self.ledger.read('migrate')
        self.assertEqual(missing, migrate_record['applied_migrations'])
        self.assertIn(229, state['ids'])
        self.assertIn(230, state['ids'])
        self.assertTrue(any('SELECT count(*) FROM public."Events" WHERE "Id" = 230;' in q for q in sql_calls))
        with patch.object(rehearsal.backup, '_postgres_tools', side_effect=FileNotFoundError('/usr/lib/postgresql/18')), \
                patch.object(rehearsal.release, 'repo_migrations', return_value=list(self.manifest['expected_migrations'])):
            with self.assertRaises(ValueError):
                rehearsal.run_neon_branch_rehearsal(
                    self.ledger, self.manifest, self.contract, self.recovery_plan,
                    branch=branch, expected_host='ep-rehearsal.test.aws.neon.tech',
                    owner_env={'PGHOST': 'ep-rehearsal.test.aws.neon.tech'}, runtime_password='example-runtime-pw',
                )


if __name__ == '__main__':
    unittest.main()
