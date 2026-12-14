"""Real PG18, real GPG, approval, and bash cleanup tests for F-11, F-12, F-33, F-35, F-40, F-42."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import secrets
import signal
import subprocess
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from infra.cloud import operator_release as operator
from infra.cloud import populated_backup as backup
from infra.cloud import populated_rehearsal_sql as reh_sql
from infra.cloud import populated_restore as restore
from infra.cloud import populated_snapshot as snapshot
from infra.cloud.durable_evidence import Ledger

ROOT = Path(__file__).resolve().parents[3]
PG_TEST_ENV = {
    'PGHOST': os.environ.get('GOLDTECH_TEST_PGHOST', '127.0.0.1'),
    'PGPORT': os.environ.get('GOLDTECH_TEST_PGPORT', '15432'),
    'PGUSER': os.environ.get('GOLDTECH_TEST_PGUSER', 'goldtech_test'),
    'PGPASSWORD': os.environ.get('GOLDTECH_TEST_PGPASSWORD', 'GoldtechLocalRemTest123!'),
}


def _psql(database, query, *, env_overrides=None):
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | PG_TEST_ENV | {'PGDATABASE': database} | (env_overrides or {})
    res = subprocess.run(
        ['psql', '-XqAt', '-v', 'ON_ERROR_STOP=1'],
        input=query.encode('utf-8'), env=env, capture_output=True, timeout=30,
    )
    if res.returncode != 0:
        raise RuntimeError(res.stderr.decode('utf-8', errors='replace').strip())
    return res.stdout.decode('utf-8').strip()


def _pg18_available():
    try:
        return _psql('postgres', "SELECT current_setting('server_version_num')::int / 10000;") == '18'
    except Exception:
        return False


class RealPostgres18PrivilegeAndCanaryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not _pg18_available():
            raise unittest.SkipTest('Isolated PostgreSQL 18 test server is not reachable on 127.0.0.1:15432')

    def _create_scratch_db(self):
        nonce = secrets.token_hex(6)
        db_name = f'goldtech_acl_{nonce}'
        owner_role = f'goldtech_own_{nonce}'
        runtime_role = f'goldtech_rt_{nonce}'
        marker = f'goldtech-neon-synthetic-v1/project-test-1/br-test-{nonce}/goldtech_synthetic'
        _psql('postgres', f"""
            CREATE ROLE {owner_role} LOGIN INHERIT CREATEDB CREATEROLE NOSUPERUSER NOREPLICATION NOBYPASSRLS PASSWORD 'own-pass';
            CREATE ROLE {runtime_role} LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD 'rt-pass';
            CREATE DATABASE {db_name} OWNER {owner_role};
            REVOKE CONNECT, TEMPORARY ON DATABASE {db_name} FROM PUBLIC;
            GRANT CONNECT ON DATABASE {db_name} TO {runtime_role};
        """)

        def cleanup():
            _psql('postgres', f"""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{db_name}' AND pid <> pg_backend_pid();
            """)
            _psql('postgres', f'DROP DATABASE IF EXISTS {db_name};')
            _psql('postgres', f'DROP ROLE IF EXISTS {runtime_role};')
            _psql('postgres', f'DROP ROLE IF EXISTS {owner_role};')

        self.addCleanup(cleanup)
        return db_name, owner_role, runtime_role, marker

    def _bootstrap_schema(self, db_name, owner_role, runtime_role, marker):
        schema_sql = reh_sql.POPULATE_SCHEMA_SQL.replace(
            'goldtech-neon-synthetic-v1/rehearsal/br-rehearsal/goldtech_synthetic', marker,
        )
        grants_sql = reh_sql.GRANTS_SQL.replace('goldtech_runtime', runtime_role)
        _psql(db_name, f'SET ROLE {owner_role};\n' + schema_sql + grants_sql)
        _psql(db_name, f'REVOKE CREATE ON SCHEMA public FROM PUBLIC;')

    # --- F-33: init-runtime.sql real PG 18 verification ---

    def test_f33_init_runtime_sql_enforces_noinherit_and_revokes_public_on_real_pg18(self):
        init_sql = (ROOT / 'infra/staging/init-runtime.sql').read_text()
        self.assertIn('NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS', init_sql)
        self.assertIn('REVOKE CONNECT, TEMPORARY ON DATABASE %I FROM PUBLIC', init_sql)

        nonce = secrets.token_hex(6)
        db_name = f'goldtech_f33_{nonce}'
        rt_role = f'goldtech_rt_{nonce}'
        _psql('postgres', f'CREATE DATABASE {db_name};')
        self.addCleanup(lambda: (
            _psql('postgres', f"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{db_name}' AND pid <> pg_backend_pid();"),
            _psql('postgres', f'DROP DATABASE IF EXISTS {db_name};'),
            _psql('postgres', f'DROP ROLE IF EXISTS {rt_role};'),
        ))
        patched_sql = init_sql.replace('goldtech_runtime', rt_role)
        with tempfile.NamedTemporaryFile('w', suffix='.sql', delete=False) as tf:
            tf.write(patched_sql)
            sql_path = Path(tf.name)
        self.addCleanup(lambda: sql_path.unlink(missing_ok=True))
        env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | PG_TEST_ENV | {
            'PGDATABASE': db_name,
            'POSTGRES_RUNTIME_PASSWORD': 'ExampleInitPass123!',
            'POSTGRES_DB': db_name,
        }
        subprocess.run(['psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-f', str(sql_path)],
                       env=env, check=True, capture_output=True, timeout=30)
        row = _psql(db_name, f"""
            SELECT concat_ws('|',
                (SELECT rolinherit::text FROM pg_roles WHERE rolname = '{rt_role}'),
                (SELECT rolcanlogin::text FROM pg_roles WHERE rolname = '{rt_role}'),
                (SELECT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)::text
                 FROM pg_roles WHERE rolname = '{rt_role}'),
                has_database_privilege('public', '{db_name}', 'CONNECT')::text,
                has_database_privilege('public', '{db_name}', 'TEMPORARY')::text,
                has_database_privilege('{rt_role}', '{db_name}', 'CONNECT')::text,
                has_schema_privilege('public', 'public', 'CREATE')::text
            );
        """)
        self.assertEqual('false|true|false|false|false|true|false', row)

    # --- F-11: Complete privilege matrix & fail-closed seed_target on real PG 18 ---

    def test_f11_complete_privilege_matrix_and_seed_target_on_real_pg18(self):
        db_name, owner_role, runtime_role, marker = self._create_scratch_db()
        self._bootstrap_schema(db_name, owner_role, runtime_role, marker)
        exec_sql = lambda q: _psql(db_name, q)

        with patch.multiple(restore, DATABASE=db_name, OWNER=owner_role, RUNTIME=runtime_role):
            # Clean bootstrapped DB passes full privilege matrix + seed_target marker
            restore.verify_seed_target_marker(exec_sql, marker)
            acls = restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
            self.assertTrue(all(acls['checks'].values()))

            # Negative tests: inject each privilege drift and prove verify_roles_and_acls REJECTS it!
            drifts = [
                ('AspNetRoles_insert_delete',
                 f'GRANT INSERT, DELETE ON public."AspNetRoles" TO {runtime_role};',
                 f'REVOKE INSERT, DELETE ON public."AspNetRoles" FROM {runtime_role};'),
                ('AspNetUserRoles_update',
                 f'GRANT UPDATE ON public."AspNetUserRoles" TO {runtime_role};',
                 f'REVOKE UPDATE ON public."AspNetUserRoles" FROM {runtime_role};'),
                ('AspNetUsers_delete',
                 f'GRANT DELETE ON public."AspNetUsers" TO {runtime_role};',
                 f'REVOKE DELETE ON public."AspNetUsers" FROM {runtime_role};'),
                ('Events_trigger',
                 f'GRANT TRIGGER ON public."Events" TO {runtime_role};',
                 f'REVOKE TRIGGER ON public."Events" FROM {runtime_role};'),
                ('AssetServiceTags_select',
                 f'GRANT SELECT ON SEQUENCE public."AssetServiceTags" TO {runtime_role};',
                 f'REVOKE SELECT ON SEQUENCE public."AssetServiceTags" FROM {runtime_role};'),
                ('default_acl_runtime',
                 f'ALTER DEFAULT PRIVILEGES FOR ROLE {owner_role} IN SCHEMA public GRANT SELECT ON TABLES TO {runtime_role};',
                 f'ALTER DEFAULT PRIVILEGES FOR ROLE {owner_role} IN SCHEMA public REVOKE SELECT ON TABLES FROM {runtime_role};'),
                ('public_temp',
                 f'GRANT TEMPORARY ON DATABASE {db_name} TO PUBLIC;',
                 f'REVOKE TEMPORARY ON DATABASE {db_name} FROM PUBLIC;'),
            ]
            for label, inject_sql, revert_sql in drifts:
                with self.subTest(drift=label):
                    exec_sql(inject_sql)
                    try:
                        with self.assertRaises(ValueError):
                            restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
                    finally:
                        exec_sql(revert_sql)
            # Re-verify clean after reverts
            restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)

            # Missing goldtech_operations.seed_target fails BOTH verify_seed_target_marker (default required=True) AND verify_roles_and_acls!
            exec_sql('DROP TABLE goldtech_operations.seed_target;')
            with self.assertRaisesRegex(ValueError, 'Missing goldtech_operations.seed_target'):
                restore.verify_seed_target_marker(exec_sql, marker)
            with self.assertRaisesRegex(ValueError, 'operations_schema_hardened'):
                restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)

    # --- F-42: Canary Commands preservation on real PG 18 ---

    def test_f42_canary_commands_preservation_on_real_pg18(self):
        db_name, owner_role, runtime_role, marker = self._create_scratch_db()
        self._bootstrap_schema(db_name, owner_role, runtime_role, marker)
        exec_sql = lambda q: _psql(db_name, q)
        canary_tid = '11111111-1111-4111-8111-111111111111'
        canary_actor = '10000000-0000-4000-8000-000000000002'  # sales-01@goldtech.example
        other_actor = '10000000-0000-4000-8000-000000000001'   # tech-01@goldtech.example

        # Seed one unexpired pre-existing command (id=1 already exists, expires +1d) and one already-expired command (id=2)
        exec_sql(f"""
            INSERT INTO public."Commands" ("Id", "ActorId", "Operation", "Key", "ExpiresAt")
            VALUES (2, '{other_actor}', 'expired-op', 'idem-exp', NOW() - interval '1 hour');
        """)

        with patch.multiple(restore, DATABASE=db_name, OWNER=owner_role, RUNTIME=runtime_role):
            before = restore.capture_snapshot(exec_sql, canary_ticket_ids=[canary_tid])
            expected_after = list(reh_sql.BASELINE_MIGRATIONS)

            # 1. Expected canary command insertion + legitimate deletion of already-expired row PASSES!
            exec_sql(f"""
                INSERT INTO public."Commands" ("Id", "ActorId", "Operation", "Key", "ExpiresAt")
                VALUES (10, '{canary_actor}', '{canary_tid}/worklogs', 'idem-canary', NOW() + interval '1 hour');
                DELETE FROM public."Commands" WHERE "Id" = 2;
            """)
            res = restore.verify_canary_preservation(
                before, exec_sql, expected_after, [canary_tid],
                canary_accounts=['sales-01@goldtech.example'],
                allowed_canary_operations=['read_ticket', 'record_work_log'],
            )
            self.assertTrue(res['preserved'])

            # 2. Unexpected unrelated command insertion (wrong operation) FAILS!
            exec_sql(f"""
                INSERT INTO public."Commands" ("Id", "ActorId", "Operation", "Key", "ExpiresAt")
                VALUES (11, '{canary_actor}', '99999999-9999-4999-8999-999999999999/worklogs', 'idem-bad', NOW() + interval '1 hour');
            """)
            with self.assertRaisesRegex(ValueError, 'non-canary Commands'):
                restore.verify_canary_preservation(
                    before, exec_sql, expected_after, [canary_tid],
                    canary_accounts=['sales-01@goldtech.example'],
                    allowed_canary_operations=['read_ticket', 'record_work_log'],
                )
            exec_sql('DELETE FROM public."Commands" WHERE "Id" = 11;')

            # 3. Command inserted by non-canary actor FAILS!
            exec_sql(f"""
                INSERT INTO public."Commands" ("Id", "ActorId", "Operation", "Key", "ExpiresAt")
                VALUES (12, '{other_actor}', '{canary_tid}/worklogs', 'idem-other', NOW() + interval '1 hour');
            """)
            with self.assertRaisesRegex(ValueError, 'non-canary actor'):
                restore.verify_canary_preservation(
                    before, exec_sql, expected_after, [canary_tid],
                    canary_accounts=['sales-01@goldtech.example'],
                    allowed_canary_operations=['read_ticket', 'record_work_log'],
                )
            exec_sql('DELETE FROM public."Commands" WHERE "Id" = 12;')

            # 4. Mutating existing unexpired command FAILS!
            exec_sql('UPDATE public."Commands" SET "Key" = \'tampered\' WHERE "Id" = 1;')
            with self.assertRaisesRegex(ValueError, 'unexpired Commands row mutated'):
                restore.verify_canary_preservation(
                    before, exec_sql, expected_after, [canary_tid],
                    canary_accounts=['sales-01@goldtech.example'],
                    allowed_canary_operations=['read_ticket', 'record_work_log'],
                )

            # 5. Deleting existing unexpired command FAILS!
            exec_sql('DELETE FROM public."Commands" WHERE "Id" = 1;')
            with self.assertRaisesRegex(ValueError, 'unexpired Commands row deleted'):
                restore.verify_canary_preservation(
                    before, exec_sql, expected_after, [canary_tid],
                    canary_accounts=['sales-01@goldtech.example'],
                    allowed_canary_operations=['read_ticket', 'record_work_log'],
                )


class BackupApprovalAndCleanupHardeningTests(unittest.TestCase):
    # --- F-12: Real GPG round-trip, key separation, symlink rejection, ~/.gnupg untouched ---

    def test_f12_real_gpg_round_trip_key_separation_symlink_rejection_and_gnupg_untouched(self):
        spec = importlib.util.spec_from_file_location('neon_ops_f12', ROOT / 'infra/cloud/neon-operations.py')
        ops = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(ops)

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            fake_home = root / 'fake-home'; fake_home.mkdir(mode=0o700)
            archive_dir = root / 'archives'; archive_dir.mkdir(mode=0o700)
            key_dir = root / 'keys'; key_dir.mkdir(mode=0o700)
            key_file = key_dir / 'recovery-key'
            key_file.write_text(secrets.token_hex(32)); key_file.chmod(0o600)

            # 1. Real GPG symmetric encrypt & decrypt using ephemeral 0700 homedir leaves HOME/.gnupg untouched!
            with patch.dict(os.environ, {'HOME': str(fake_home)}):
                secret = backup.load_separate_recovery_key(archive_dir / 'pre.dump.gpg', key_file)
                payload = b'PGDMP\x01synthetic-real-gpg-test-payload-' + os.urandom(256)
                ciphertext = backup.gpg_symmetric(secret, payload, decrypt=False)
                self.assertNotEqual(payload, ciphertext)
                plaintext = backup.gpg_symmetric(secret, ciphertext, decrypt=True)
                self.assertEqual(payload, plaintext)
            self.assertFalse((fake_home / '.gnupg').exists())

            # 2. Reject co-located, nested, and symlink-aliased recovery key in neon-operations & operator_release!
            colocated = archive_dir / 'colocated-key'
            colocated.write_text(secrets.token_hex(32)); colocated.chmod(0o600)
            nested_dir = archive_dir / 'sub'; nested_dir.mkdir(mode=0o700)
            nested_key = nested_dir / 'nested-key'
            nested_key.write_text(secrets.token_hex(32)); nested_key.chmod(0o600)
            link_dir = root / 'symlink-to-archives'
            link_dir.symlink_to(archive_dir, target_is_directory=True)

            ledger_key = root / 'ledger-hmac-key'
            ledger_key.write_bytes(b'k' * 32); ledger_key.chmod(0o600)
            for bad_key in (colocated, nested_key, link_dir / 'colocated-key'):
                with self.subTest(bad_key=bad_key.name):
                    with self.assertRaises((ValueError, OSError)):
                        backup.load_separate_recovery_key(archive_dir / 'pre.dump.gpg', bad_key)
                    with patch.object(ops, 'run', return_value=b'pg_dump (PostgreSQL) 18.4\n'):
                        with self.assertRaises(ops.RehearsalError):
                            ops.backup_restore({}, archive_dir / 'pre.dump.gpg', bad_key)
                    ledger = Ledger(archive_dir, ledger_key)
                    with self.assertRaises((ValueError, OSError)):
                        operator.run_durable(
                            SimpleNamespace(recovery_key=bad_key, sha='a' * 40, image='img'),
                            ledger, {}, {'service_id': 'srv-1', 'deploy_id': 'dep-1'}, {}, {}, 'marker',
                        )

    # --- F-35: operator_release.approved_review strictness ---

    def test_f35_operator_release_approved_review_rejects_edited_revoked_superseded_malformed_and_unpaginated(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            ldir = root / 'rel'; ldir.mkdir(mode=0o700)
            key = root / 'key'; key.write_bytes(b'k' * 32); key.chmod(0o600)
            ledger = Ledger(ldir, key)
            for fname, body in (('image-scan.json', b'{"ok":1}'), ('dependency-scan.json', b'{"ok":2}')):
                p = ldir / fname; p.write_bytes(body); p.chmod(0o600)
            img_h = hashlib.sha256(b'{"ok":1}').hexdigest()
            dep_h = hashlib.sha256(b'{"ok":2}').hexdigest()
            binding = {'source_sha': 'a' * 40, 'image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'b' * 64,
                       'workspace': 'tea-example123'}
            qa = {'service_id': 'srv-example123', 'deploy_id': 'dep-qa123'}
            body = '\n'.join([
                'Goldtech durable synthetic staging approved',
                binding['source_sha'], binding['image'], operator.TARGET, binding['workspace'],
                qa['service_id'], qa['deploy_id'], img_h, dep_h,
            ])
            valid_comment = {
                'id': 50, 'issue_url': operator.BASE + '/issues/43',
                'user': {'login': operator.OWNER}, 'author_association': 'OWNER',
                'body': body, 'created_at': '2026-12-12T04:00:00Z', 'updated_at': '2026-12-12T04:00:00Z',
            }
            args = SimpleNamespace(approval_comment=50)
            with patch.dict(os.environ, {'GH_TOKEN': 'tok'}), \
                    patch.object(operator, 'request', return_value=valid_comment), \
                    patch.object(operator, '_github_paginated', return_value=([valid_comment], True)):
                hashes = operator.approved_review(args, ledger, binding, qa)
            self.assertEqual({'image-scan.json': img_h, 'dependency-scan.json': dep_h}, hashes)

            bad_cases = [
                ('missing_id', SimpleNamespace(approval_comment=None), valid_comment, [], True),
                ('edited', args, valid_comment | {'updated_at': '2026-12-12T04:05:00Z'}, [], True),
                ('extra_line', args, valid_comment | {'body': body + '\nREVOKED'}, [], True),
                ('wrong_author', args, valid_comment | {'user': {'login': 'other'}}, [], True),
                ('wrong_association', args, valid_comment | {'author_association': 'MEMBER'}, [], True),
                ('later_owner_hold', args, valid_comment, [{
                    'id': 51, 'user': {'login': operator.OWNER},
                    'created_at': '2026-12-12T04:01:00Z', 'updated_at': '2026-12-12T04:01:00Z', 'body': 'HOLD',
                }], True),
                ('earlier_edited_after', args, valid_comment, [{
                    'id': 40, 'user': {'login': operator.OWNER},
                    'created_at': '2026-12-12T03:00:00Z', 'updated_at': '2026-12-12T04:02:00Z', 'body': 'superseded',
                }], True),
                ('malformed_inventory', args, valid_comment, [{'id': 'bad'}], True),
                ('incomplete_pagination', args, valid_comment, [valid_comment], False),
            ]
            for label, case_args, cmt, inv, complete in bad_cases:
                with self.subTest(case=label), patch.dict(os.environ, {'GH_TOKEN': 'tok'}), \
                        patch.object(operator, 'request', return_value=cmt), \
                        patch.object(operator, '_github_paginated', return_value=(inv, complete)):
                    with self.assertRaises(ValueError):
                        operator.approved_review(case_args, ledger, binding, qa)

    # --- F-40: rehearse-migration.sh cleanup trap fault tolerance ---

    def test_f40_rehearse_migration_cleanup_preserves_exit_code_and_deletes_secrets(self):
        script = (ROOT / 'infra/cloud/rehearse-migration.sh').read_text()
        start = script.index('runner_temp_real=')
        end = script.index('trap cleanup EXIT') + len('trap cleanup EXIT')
        setup_and_trap = script[start:end]

        with tempfile.TemporaryDirectory() as tmp:
            runner_temp = Path(tmp) / 'runner-temp'; runner_temp.mkdir(mode=0o700)
            # 1. Failing docker rm & docker network rm MUST still delete $work secrets & preserve exit code 42!
            harness = f"""#!/usr/bin/env bash
set -euo pipefail
export RUNNER_TEMP='{runner_temp}'
docker() {{ echo "failing docker $*" >&2; return 1; }}
{setup_and_trap}
db_created=true
network_created=true
image_created=true
printf 'secret-key' > "$work/key"
printf 'POSTGRES_PASSWORD=secret' > "$work/postgres.env"
echo "WORK=$work"
exit 42
"""
            res = subprocess.run(['bash', '-c', harness], capture_output=True, text=True, timeout=15)
            self.assertEqual(42, res.returncode)
            work_path = Path(res.stdout.strip().split('WORK=', 1)[1])
            self.assertFalse(work_path.exists(), 'Ephemeral secret dir was not removed after failing docker cleanup')
            self.assertIn('cleanup warning', res.stderr)

            # 2. SIGINT triggers cleanup trap, removes $work secrets, and exits 130!
            sig_harness = f"""#!/usr/bin/env bash
set -euo pipefail
export RUNNER_TEMP='{runner_temp}'
docker() {{ return 1; }}
{setup_and_trap}
db_created=true
printf 'secret' > "$work/key"
echo "WORK=$work"
kill -INT $$
"""
            res_sig = subprocess.run(['bash', '-c', sig_harness], capture_output=True, text=True, timeout=15)
            self.assertEqual(130, res_sig.returncode)
            sig_work = Path(res_sig.stdout.strip().split('WORK=', 1)[1])
            self.assertFalse(sig_work.exists())

            # 3. Symlinked $work is safely refused (never followed by rm -rf)!
            victim = Path(tmp) / 'victim'; victim.mkdir(mode=0o700)
            (victim / 'keep').write_text('precious')
            sym_harness = f"""#!/usr/bin/env bash
set -euo pipefail
export RUNNER_TEMP='{runner_temp}'
docker() {{ return 0; }}
{setup_and_trap}
rm -rf -- "$work"
ln -s '{victim}' "$work"
exit 7
"""
            res_sym = subprocess.run(['bash', '-c', sym_harness], capture_output=True, text=True, timeout=15)
            self.assertEqual(7, res_sym.returncode)
            self.assertTrue((victim / 'keep').exists())

    def test_populated_restore_and_rehearsal_import_without_circular_import(self):
        for expr in (
            'import infra.cloud.populated_restore as r, infra.cloud.populated_rehearsal as h; '
            'assert len(r.RUNTIME_PRIVILEGE_MATRIX) == 22; '
            'assert callable(r.invalidate_restored_credentials_and_sessions); '
            'assert callable(h.run_neon_branch_rehearsal)',
            'import infra.cloud.registry_release as reg; '
            'assert callable(reg.verify_image) and reg.REGISTRY.startswith("ghcr.io/")',
        ):
            res = subprocess.run(
                ['python3', '-c', expr],
                cwd=str(ROOT), capture_output=True, text=True, timeout=15,
            )
            self.assertEqual(0, res.returncode, res.stderr)

    def test_acc12_post_restore_invalidation_and_rehearse_script_22_table_matrix(self):
        # 1. 10-migration schema (separate mutate + verify SQL calls)
        captured = []
        def fake_exec_10(sql):
            captured.append(sql)
            if 'has_credentials' in sql: return json.dumps({'has_credentials': True, 'has_account_version': True})
            if 'expected_rotated_users' in sql:
                return json.dumps({'account_credentials_table_present': True, 'revoked_credentials': 2, 'deleted_sessions': 3, 'expected_rotated_users': 2, 'rotated_users': 2})
            return json.dumps({'remaining_sessions': 0, 'remaining_active_credentials': 0})
        result = restore.invalidate_restored_credentials_and_sessions(fake_exec_10)
        self.assertTrue(result['verified'] and result['revoked_credentials'] == 2 and result['deleted_sessions'] == 3)
        self.assertEqual(3, len(captured))
        self.assertIn('UPDATE public."AccountCredentials"', captured[1])
        self.assertIn('remaining_sessions', captured[2])

        # 2. 9-migration schema (AccountCredentials absent — pre-v1.3.0 backup)
        captured9 = []
        def fake_exec_9(sql):
            captured9.append(sql)
            if 'has_credentials' in sql: return json.dumps({'has_credentials': False, 'has_account_version': False})
            if 'expected_rotated_users' in sql:
                return json.dumps({'account_credentials_table_present': False, 'revoked_credentials': 0, 'deleted_sessions': 4, 'expected_rotated_users': 2, 'rotated_users': 2})
            return json.dumps({'remaining_sessions': 0, 'remaining_active_credentials': 0})
        result9 = restore.invalidate_restored_credentials_and_sessions(fake_exec_9)
        self.assertTrue(result9['verified'] and not result9['account_credentials_table_present'])
        self.assertNotIn('AccountCredentials', captured9[1])

        # 3. Fail-closed when any session remains after invalidation
        def fake_exec_fail(sql):
            if 'has_credentials' in sql: return json.dumps({'has_credentials': True, 'has_account_version': True})
            if 'expected_rotated_users' in sql:
                return json.dumps({'account_credentials_table_present': True, 'revoked_credentials': 0, 'deleted_sessions': 0, 'expected_rotated_users': 1, 'rotated_users': 0})
            return json.dumps({'remaining_sessions': 1, 'remaining_active_credentials': 0})
        with self.assertRaises(ValueError):
            restore.invalidate_restored_credentials_and_sessions(fake_exec_fail)

        script = (ROOT / 'infra/cloud/rehearse-migration.sh').read_text()
        for row in ("('AccountCredentials', true, true, true, true)", "('Sessions', true, true, true, true)",
                    "('AspNetUserRoles', true, true, false, true)", "('AspNetUsers', true, true, true, false)"):
            self.assertIn(row, script)


if __name__ == '__main__':
    unittest.main()
