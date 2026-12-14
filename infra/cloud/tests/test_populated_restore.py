import json
from pathlib import Path
import secrets
import tempfile
import unittest
from unittest.mock import patch

from infra.cloud import populated_backup as backup
from infra.cloud import populated_restore as restore


SAMPLE_ROLES = b"""--
-- PostgreSQL database cluster dump
--
\\restrict abc123XYZ
SET default_transaction_read_only = off;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
CREATE ROLE cloud_admin;
ALTER ROLE cloud_admin WITH SUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS;
CREATE ROLE neon_superuser;
ALTER ROLE neon_superuser WITH NOSUPERUSER INHERIT CREATEROLE CREATEDB NOLOGIN NOREPLICATION BYPASSRLS;
CREATE ROLE goldtech_synthetic_owner;
ALTER ROLE goldtech_synthetic_owner WITH NOSUPERUSER INHERIT CREATEROLE CREATEDB LOGIN NOREPLICATION NOBYPASSRLS;
CREATE ROLE goldtech_runtime;
ALTER ROLE goldtech_runtime WITH NOSUPERUSER NOINHERIT NOCREATEROLE NOCREATEDB NOLOGIN NOREPLICATION NOBYPASSRLS;
CREATE ROLE postgres;
ALTER ROLE postgres WITH SUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS;
GRANT neon_superuser TO goldtech_synthetic_owner WITH ADMIN OPTION GRANTED BY cloud_admin;
\\unrestrict abc123XYZ
"""


class PopulatedRestoreTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.archive_dir = self.root / 'archives'; self.archive_dir.mkdir(mode=0o700)
        self.key_dir = self.root / 'keys'; self.key_dir.mkdir(mode=0o700)
        self.key = self.key_dir / 'recovery-key'
        self.key.write_text(secrets.token_hex(32)); self.key.chmod(0o600)
        self.archive = self.archive_dir / 'pre.dump.gpg'
        self.binding = {
            'target_sha256': 'a' * 64,
            'source_sha': 'b' * 40,
            'image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'c' * 64,
        }

    def test_sanitize_roles_sql_preserves_owner_and_runtime_and_handles_neon_roles(self):
        sanitized, meta = restore.sanitize_roles_sql(SAMPLE_ROLES)
        text = sanitized.decode('utf-8')
        self.assertIn('CREATE ROLE "goldtech_synthetic_owner";', text)
        self.assertIn('CREATE ROLE "goldtech_runtime";', text)
        self.assertIn(
            'ALTER ROLE "goldtech_runtime" WITH NOSUPERUSER NOINHERIT NOCREATEROLE NOCREATEDB NOLOGIN NOREPLICATION NOBYPASSRLS;',
            text,
        )
        self.assertNotIn('CREATE ROLE "postgres"', text)
        self.assertNotIn('SUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS', text)
        self.assertIn('CREATE ROLE "neon_superuser" NOLOGIN NOSUPERUSER', text)
        self.assertIn('GRANT "neon_superuser" TO "goldtech_synthetic_owner";', text)
        self.assertFalse(meta['runtime_can_login'])
        self.assertIn('goldtech_runtime', meta['roles_created'])

    def test_sanitize_roles_sql_rejects_injection_passwords_and_privilege_escalation(self):
        bad_payloads = [
            b'',
            b'\x00CREATE ROLE goldtech_runtime;',
            SAMPLE_ROLES + b'\n\\! id\n',
            SAMPLE_ROLES.replace(b'NOLOGIN NOREPLICATION', b"NOLOGIN PASSWORD 'secret' NOREPLICATION"),
            SAMPLE_ROLES + b'\nGRANT goldtech_synthetic_owner TO goldtech_runtime;\n',
            SAMPLE_ROLES + b'\nGRANT goldtech_synthetic_owner TO GOLDTECH_RUNTIME;\n',
            SAMPLE_ROLES.replace(b'NOSUPERUSER NOINHERIT', b'SUPERUSER NOINHERIT'),
            SAMPLE_ROLES.replace(b'NOSUPERUSER NOINHERIT', b'NOSUPERUSER INHERIT'),
            SAMPLE_ROLES.replace(b'NOBYPASSRLS;', b'BYPASSRLS;'),
            SAMPLE_ROLES + b'\nDO $$ BEGIN RAISE NOTICE \'x\'; END $$;\n',
            b'CREATE ROLE goldtech_synthetic_owner;\n',
        ]
        for payload in bad_payloads:
            with self.subTest(payload=payload[:60]), self.assertRaises(ValueError):
                restore.sanitize_roles_sql(payload)

    def test_verify_roles_and_acls_fails_closed_on_any_violation(self):
        passing = {key: True for key in restore.REQUIRED_ACL_CHECKS}
        acls = [{'name': 'Tickets', 'owner': restore.OWNER, 'can_select': True,
                 'can_insert': True, 'can_update': True, 'can_delete': False, 'can_truncate': False}]

        def exec_ok(query):
            return json.dumps(passing) if 'database_owner_ok' in query else json.dumps(acls)

        result = restore.verify_roles_and_acls(exec_ok, require_login=False, require_connect=False)
        self.assertEqual(acls, result['table_acls'])
        for key in passing:
            broken = passing | {key: False}
            with self.subTest(key=key), self.assertRaises(ValueError):
                restore.verify_roles_and_acls(lambda q, b=broken: json.dumps(b))

    def _fake_snapshot_sql(self, *, extra_ticket_col=False, mutate_ticket_hash=False,
                           migrations=None, seq_last=10, drop_constraint=False):
        migrations = migrations or ['20261101120408_InitialPilot']
        table_meta = []
        for table in restore.REQUIRED_TABLES:
            cols = ['Id', 'Name'] + (['Department'] if extra_ticket_col and table == 'Tickets' else [])
            table_meta.append({'name': table, 'owner': restore.OWNER, 'columns': cols})
        constraints = [
            {'name': 'PK_Tickets', 'table_name': 'Tickets', 'kind': 'p', 'definition': 'PRIMARY KEY ("Id")'},
        ]
        if not drop_constraint:
            constraints.append(
                {'name': 'FK_Events_Tickets', 'table_name': 'Events', 'kind': 'f',
                 'definition': 'FOREIGN KEY ("TicketId") REFERENCES "Tickets"("Id")'}
            )

        def runner(query):
            if 'database_owner_ok' in query:
                return json.dumps({key: True for key in restore.REQUIRED_ACL_CHECKS})
            if 'pg_attribute' in query:
                return json.dumps(table_meta)
            if 'row_count' in query:
                is_tickets = '"Tickets"' in query
                digest = ('9' * 64) if (mutate_ticket_hash and is_tickets) else ('1' * 64)
                return json.dumps({'row_count': 5, 'sha256': digest})
            if "c.relkind = 'S'" in query:
                return json.dumps(list(restore.REQUIRED_SEQUENCES))
            if 'last_value' in query:
                return json.dumps({'last_value': seq_last, 'is_called': True})
            if 'pg_constraint' in query:
                return json.dumps(constraints)
            if '__EFMigrationsHistory' in query and 'MigrationId' in query:
                return json.dumps(migrations)
            if 'goldtech_operations.seed_target' in query and 'CASE' in query:
                return 'goldtech-neon-synthetic-v1/p/br-1/goldtech_synthetic'
            if 'has_credentials' in query:
                return json.dumps({'has_credentials': True, 'has_account_version': True})
            if 'expected_rotated_users' in query:
                return json.dumps({
                    'account_credentials_table_present': True,
                    'revoked_credentials': 1, 'deleted_sessions': 2,
                    'expected_rotated_users': 2, 'rotated_users': 2,
                })
            if 'remaining_sessions' in query:
                return json.dumps({'remaining_sessions': 0, 'remaining_active_credentials': 0})
            return json.dumps([{'name': 'Tickets', 'owner': restore.OWNER}])

        return runner

    def test_capture_compare_and_verify_preservation(self):
        before_sql = self._fake_snapshot_sql(migrations=['20261101120408_InitialPilot'])
        before = restore.capture_snapshot(before_sql)
        same = restore.capture_snapshot(before_sql)
        restore.compare_snapshots(before, same)

        # Adding a column on Tickets preserves projected pre-existing columns
        after_sql = self._fake_snapshot_sql(
            extra_ticket_col=True,
            migrations=['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
        )
        preserved = restore.verify_preservation(
            before, after_sql,
            ['20261101120408_InitialPilot'],
            ['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
        )
        self.assertTrue(preserved['preserved'])

        # Mutated row checksum fails preservation
        mutated_sql = self._fake_snapshot_sql(
            extra_ticket_col=True, mutate_ticket_hash=True,
            migrations=['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
        )
        with self.assertRaises(ValueError):
            restore.verify_preservation(
                before, mutated_sql,
                ['20261101120408_InitialPilot'],
                ['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
            )

        # Sequence drift during barrier fails preservation
        drift_sql = self._fake_snapshot_sql(
            extra_ticket_col=True, seq_last=11,
            migrations=['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
        )
        with self.assertRaises(ValueError):
            restore.verify_preservation(
                before, drift_sql,
                ['20261101120408_InitialPilot'],
                ['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
            )

        # Dropped constraint fails preservation
        dropped_sql = self._fake_snapshot_sql(
            extra_ticket_col=True, drop_constraint=True,
            migrations=['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
        )
        with self.assertRaises(ValueError):
            restore.verify_preservation(
                before, dropped_sql,
                ['20261101120408_InitialPilot'],
                ['20261101120408_InitialPilot', '20261211003500_PracticalWorkflowAlignment'],
            )

        # M3/C1: seed_target marker mismatch fails closed
        restore.verify_seed_target_marker(before_sql, 'goldtech-neon-synthetic-v1/p/br-1/goldtech_synthetic', required=True)
        with self.assertRaises(ValueError):
            restore.verify_seed_target_marker(before_sql, 'goldtech-neon-synthetic-v1/p/br-other/goldtech_synthetic', required=True)

    def test_verify_restore_uses_isolated_network_preserves_acl_owner_and_cleans_up(self):
        backup.seal(self.archive, self.key, b'PGDMP\x01synthetic', SAMPLE_ROLES, self.binding)
        fake_id = 'a' * 64
        commands = []
        sql_runner = self._fake_snapshot_sql()

        def fake_docker(args, label, *, data=None, timeout=180):
            commands.append(args)
            if args[:2] == ['docker', 'create']:
                return (fake_id + '\n').encode('ascii')
            if 'pg_restore' in args:
                self.assertNotIn('--no-owner', args)
                self.assertNotIn('--no-acl', args)
                return b''
            if 'psql' in args and '-XqAt' in args:
                return sql_runner(data.decode('utf-8')).encode('utf-8')
            return b''

        with patch.object(restore, '_docker_run', side_effect=fake_docker):
            result = restore.verify_restore(self.archive, self.key, self.binding)
        self.assertTrue(result['verified'])
        self.assertTrue(result['ownership_and_acls_restored'])
        self.assertTrue(result['post_restore_invalidation_verified'])
        create_cmd = next(c for c in commands if c[:2] == ['docker', 'create'])
        self.assertIn('--network', create_cmd)
        self.assertIn('none', create_cmd)
        self.assertIn(restore.POSTGRES, create_cmd)
        self.assertTrue(any(c[:3] == ['docker', 'rm', '-fv'] and fake_id in c for c in commands))

        # Cleanup still runs when pg_restore fails
        commands.clear()
        def fail_restore(args, label, *, data=None, timeout=180):
            commands.append(args)
            if args[:2] == ['docker', 'create']:
                return (fake_id + '\n').encode('ascii')
            if 'pg_restore' in args:
                raise ValueError('Restore database dump with ownership and ACLs failed')
            return b''

        with patch.object(restore, '_docker_run', side_effect=fail_restore):
            with self.assertRaises(ValueError):
                restore.verify_restore(self.archive, self.key, self.binding)
        self.assertTrue(any(c[:3] == ['docker', 'rm', '-fv'] and fake_id in c for c in commands))

    def test_sanitize_roles_sql_allows_neon_owner_replication_bypassrls_and_utf8_snapshot(self):
        owner_roles = SAMPLE_ROLES.replace(
            b'ALTER ROLE goldtech_synthetic_owner WITH NOSUPERUSER INHERIT CREATEROLE CREATEDB LOGIN NOREPLICATION NOBYPASSRLS;',
            b'ALTER ROLE goldtech_synthetic_owner WITH NOSUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS;',
        )
        sanitized, _ = restore.sanitize_roles_sql(owner_roles)
        self.assertIn(
            'ALTER ROLE "goldtech_synthetic_owner" WITH NOSUPERUSER INHERIT CREATEROLE CREATEDB LOGIN REPLICATION BYPASSRLS;',
            sanitized.decode('utf-8'),
        )
        with self.assertRaises(ValueError):
            restore.sanitize_roles_sql(SAMPLE_ROLES.replace(b'NOREPLICATION NOBYPASSRLS;', b'REPLICATION NOBYPASSRLS;'))
        queries = []
        base_runner = self._fake_snapshot_sql()

        def recording_runner(q):
            queries.append(q)
            return base_runner(q)

        restore.capture_snapshot(recording_runner)
        hash_queries = [q for q in queries if 'row_count' in q]
        self.assertTrue(hash_queries)
        self.assertTrue(all("convert_to(" in q and "::text::bytea" not in q for q in hash_queries))


if __name__ == '__main__':
    unittest.main()
