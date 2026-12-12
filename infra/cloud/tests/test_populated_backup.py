import hashlib
import io
import json
import os
from pathlib import Path
import secrets
import stat
import subprocess
import sys
import tarfile
import tempfile
import time
import unittest
from unittest.mock import patch

from infra.cloud import populated_backup as backup
from infra.cloud import populated_preflight as gate


class EncryptedBackupBundle(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.archive_dir = self.root / 'archives'; self.archive_dir.mkdir(mode=0o700)
        self.key_dir = self.root / 'keys'; self.key_dir.mkdir(mode=0o700)
        self.key = self.key_dir / 'recovery-key'; self.key.write_text(secrets.token_hex(32)); self.key.chmod(0o600)
        self.archive = self.archive_dir / 'pre-migration.dump.gpg'
        self.database = b'PGDMP\x01synthetic private data'
        self.roles = b'CREATE ROLE synthetic_owner;\n'
        self.manifest = {'version': 1, 'nonce': '0' * 64, 'project': 'project-example-1234',
                         'branch': 'br-staging-example-1234', 'parent_branch': 'br-parent-example-1234',
                         'database': 'goldtech_synthetic', 'workspace': 'tea-example123', 'service': 'srv-example123',
                         'current_deploy': 'dep-example123', 'source_sha': 'b' * 40, 'reviewed_head': 'c' * 40,
                         'reviewed_pr': 139, 'current_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'd' * 64,
                         'candidate_image': 'ghcr.io/codeexplorer430/goldtech-staging@sha256:' + 'e' * 64,
                         'image_config_digest': 'sha256:' + 'f' * 64,
                         'expected_migrations': ['20261101000000_Initial'], 'rehearsal_sha256': '1' * 64,
                         'image_scan_sha256': '2' * 64, 'dependency_scan_sha256': '3' * 64,
                         'barrier_contract_sha256': '4' * 64, 'recovery_plan_sha256': '5' * 64}
        self.provider = {'project': {'id': self.manifest['project'], 'pg_version': 18},
                         'branch': {'id': self.manifest['branch'], 'parent_id': self.manifest['parent_branch'],
                                    'default': False, 'expires_at': None, 'current_state': 'ready'},
                         'database': {'branch_id': self.manifest['branch'], 'name': self.manifest['database'],
                                      'owner_name': 'goldtech_synthetic_owner'},
                         'endpoints': [{'type': 'read_write', 'project_id': self.manifest['project'],
                                        'branch_id': self.manifest['branch'], 'host': 'ep-example.test.aws.neon.tech'}]}
        self.binding = {'target_sha256': gate.target_digest(self.manifest), 'source_sha': self.manifest['source_sha'],
                        'image': self.manifest['candidate_image']}

    def test_encrypted_bundle_round_trip_preserves_database_roles_and_binding(self):
        result = backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertEqual(hashlib.sha256(self.archive.read_bytes()).hexdigest(), result)
        self.assertEqual(0o600, self.archive.stat().st_mode & 0o777)
        self.assertNotIn(self.database, self.archive.read_bytes())
        self.assertNotIn(self.roles, self.archive.read_bytes())
        database, roles = backup.open_bundle(self.archive, self.key, self.binding)
        self.assertEqual(self.database, database)
        self.assertEqual(self.roles, roles)
        with self.assertRaises(ValueError):
            backup.open_bundle(self.archive, self.key, self.binding | {'source_sha': 'd' * 40})

    def test_recovery_key_must_be_separate_private_and_archive_must_not_be_overwritten(self):
        same_dir = self.archive_dir / 'key'; same_dir.write_text('private'); same_dir.chmod(0o600)
        with self.assertRaises(ValueError): backup.seal(self.archive, same_dir, self.database, self.roles, self.binding)
        self.key.chmod(0o644)
        with self.assertRaises(ValueError): backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.key.chmod(0o600)
        original_key = self.key.read_text()
        for invalid in ('', 'weak', 'a' * 63 + '\n', 'a' * 64 + '\n', '\x00' * 64):
            self.key.write_text(invalid)
            with self.subTest(invalid=len(invalid)), self.assertRaises(ValueError):
                backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.key.write_text(original_key)
        backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        original = self.archive.read_bytes()
        with self.assertRaises((ValueError, FileExistsError)): backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertEqual(original, self.archive.read_bytes())

    def test_tampered_or_wrong_key_archive_is_not_accepted(self):
        backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        ciphertext = bytearray(self.archive.read_bytes()); ciphertext[-3] ^= 1; self.archive.write_bytes(ciphertext); self.archive.chmod(0o600)
        with self.assertRaises(ValueError): backup.open_bundle(self.archive, self.key, self.binding)
        self.archive.unlink()
        backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        wrong = self.key_dir / 'wrong'; wrong.write_text(secrets.token_hex(32)); wrong.chmod(0o600)
        with self.assertRaises(ValueError): backup.open_bundle(self.archive, wrong, self.binding)

    def test_key_modified_during_encryption_cannot_produce_success(self):
        real_run = subprocess.run
        def change_key(*args, **kwargs):
            self.key.write_text(secrets.token_hex(32))
            return real_run(*args, **kwargs)
        with patch.object(backup.subprocess, 'run', side_effect=change_key):
            with self.assertRaises(ValueError):
                backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertFalse(self.archive.exists())

    def test_symlinked_ancestor_cannot_redirect_archive(self):
        real = self.root / 'real'; real.mkdir(mode=0o700)
        nested = real / 'nested'; nested.mkdir(mode=0o700)
        alias = self.root / 'alias'; alias.symlink_to(real, target_is_directory=True)
        with self.assertRaises((ValueError, OSError)):
            backup.seal(alias / 'nested' / 'backup.gpg', self.key, self.database, self.roles, self.binding)
        self.assertFalse((nested / 'backup.gpg').exists())

    def test_parent_swap_cannot_redirect_archive(self):
        redirected = self.root / 'redirected'; redirected.mkdir(mode=0o700)
        moved = self.root / 'original-archive-directory'
        original_crypt = backup._crypt
        def swap_parent(*args, **kwargs):
            encrypted = original_crypt(*args, **kwargs)
            self.archive_dir.rename(moved)
            self.archive_dir.symlink_to(redirected, target_is_directory=True)
            return encrypted
        with patch.object(backup, '_crypt', side_effect=swap_parent):
            with self.assertRaises((ValueError, OSError)):
                backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertFalse((redirected / self.archive.name).exists())

    def test_archive_directory_is_flushed_before_success(self):
        calls = []
        real_fsync = os.fsync
        def track(fd):
            calls.append(stat.S_ISDIR(os.fstat(fd).st_mode))
            return real_fsync(fd)
        with patch.object(backup.os, 'fsync', side_effect=track):
            backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertIn(True, calls)

    def test_parent_swap_during_directory_flush_cannot_report_success(self):
        redirected = self.root / 'redirected'; redirected.mkdir(mode=0o700)
        moved = self.root / 'original-archive-directory'
        real_fsync = os.fsync
        def swap_after_flush(fd):
            real_fsync(fd)
            if stat.S_ISDIR(os.fstat(fd).st_mode):
                self.archive_dir.rename(moved)
                self.archive_dir.symlink_to(redirected, target_is_directory=True)
        with patch.object(backup.os, 'fsync', side_effect=swap_after_flush):
            with self.assertRaises((ValueError, OSError)):
                backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        self.assertFalse((redirected / self.archive.name).exists())

    def test_restrictive_umask_cannot_create_an_unreadable_successful_archive(self):
        old = os.umask(0o777)
        try:
            with patch.object(backup, '_crypt', return_value=b'synthetic ciphertext'):
                backup.seal(self.archive, self.key, self.database, self.roles, self.binding)
        finally:
            os.umask(old)
        self.assertEqual(0o600, self.archive.stat().st_mode & 0o777)

    def test_recovery_key_with_hard_link_is_rejected(self):
        os.link(self.key, self.archive_dir / 'key-alias')
        with self.assertRaises(ValueError):
            backup.seal(self.archive, self.key, self.database, self.roles, self.binding)

    def test_compressed_ciphertext_cannot_expand_beyond_decryption_limit(self):
        raw = b'A' * (1024 * 1024 + 8192)
        with tempfile.TemporaryDirectory() as gnupg_dir:
            os.chmod(gnupg_dir, 0o700)
            try:
                encrypted = subprocess.run(['gpg', '--batch', '--no-options', '--no-tty', '--homedir', gnupg_dir,
                                            '--pinentry-mode', 'loopback', '--passphrase-file', str(self.key),
                                            '--symmetric', '--cipher-algo', 'AES256', '--compress-algo', 'zip'],
                                           input=raw, capture_output=True, check=True).stdout
            finally:
                subprocess.run(['gpgconf', '--homedir', gnupg_dir, '--kill', 'gpg-agent'],
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.archive.write_bytes(encrypted); self.archive.chmod(0o600)
        with patch.object(backup, 'LIMIT', 1024), patch.object(tarfile, 'open', side_effect=AssertionError('unbounded decrypt')):
            with self.assertRaises(ValueError): backup.open_bundle(self.archive, self.key, self.binding)

    def test_bounded_collector_rejects_oversized_or_stuck_processes(self):
        command = [sys.executable, '-c', 'import sys;sys.stdout.buffer.write(b"x"*10000)']
        with self.assertRaises(ValueError): backup.collect_bounded(command, {}, 100, 5)
        with self.assertRaises(ValueError):
            backup.collect_bounded([sys.executable, '-c', 'import time;time.sleep(5)'], {}, 100, 0.1)
        self.assertEqual(b'ok', backup.collect_bounded([sys.executable, '-c', 'print("ok",end="")'], {}, 100, 5))

    def test_timed_out_collector_stops_descendants_before_they_can_write(self):
        marker = self.root / 'descendant-ran'
        child = 'import pathlib,time;time.sleep(0.8);pathlib.Path(' + repr(str(marker)) + ').write_text("ran")'
        parent = ('import subprocess,sys,time;subprocess.Popen([sys.executable,"-c",' + repr(child) + ']);'
                  'print("ready",flush=True);time.sleep(5)')
        with self.assertRaises(ValueError):
            backup.collect_bounded([sys.executable, '-c', parent], {}, 100, 0.3)
        time.sleep(1)
        self.assertFalse(marker.exists())

    def test_capture_keeps_acl_and_roles_and_never_puts_password_in_arguments(self):
        owner = {'PGHOST': 'ep-example.test.aws.neon.tech', 'PGPORT': '5432', 'PGDATABASE': 'goldtech_synthetic',
                 'PGUSER': 'goldtech_synthetic_owner', 'PGPASSWORD': 'synthetic-secret', 'PGSSLMODE': 'verify-full',
                 'PGSSLROOTCERT': 'system', 'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable'}
        calls = []
        def collect(command, environment, limit, timeout):
            calls.append(command)
            self.assertNotIn(owner['PGPASSWORD'], ' '.join(command))
            name = Path(command[0]).name
            if command[-1] == '--version': return (name + ' (PostgreSQL) 18.7').encode()
            if name == 'psql': return b'goldtech_synthetic_owner|goldtech_synthetic|18|off'
            if name == 'pg_dump': return self.database
            if name == 'pg_dumpall': return self.roles
            raise AssertionError('Unexpected command')
        fake_tools = {'pg_dump': '/usr/lib/postgresql/18/bin/pg_dump',
                      'pg_dumpall': '/usr/lib/postgresql/18/bin/pg_dumpall',
                      'psql': '/usr/lib/postgresql/18/bin/psql'}
        with patch.object(backup, '_postgres_tools', return_value=fake_tools), \
                patch.object(backup, 'collect_bounded', side_effect=collect):
            backup.capture(owner, self.manifest, self.provider, self.archive, self.key)
        self.assertEqual((self.database, self.roles), backup.open_bundle(self.archive, self.key, self.binding))
        dump = next(c for c in calls if Path(c[0]).name == 'pg_dump' and '--version' not in c)
        roles = next(c for c in calls if Path(c[0]).name == 'pg_dumpall' and '--version' not in c)
        self.assertNotIn('--no-acl', dump); self.assertNotIn('--no-owner', dump)
        self.assertIn('--no-role-passwords', roles)
        for changed in (owner | {'PGHOST': 'ep-other.test.aws.neon.tech'}, owner | {'PGUSER': 'other'},
                        owner | {'PGSSLMODE': 'require'}, owner | {'PGOPTIONS': '-c search_path=shadow'}):
            with self.subTest(changed_keys=list(changed)), patch.object(backup, 'collect_bounded') as runner:
                with self.assertRaises(ValueError): backup.capture(changed, self.manifest, self.provider, self.archive, self.key)
                runner.assert_not_called()

    def test_capture_uses_only_expected_environment_and_absolute_client_binaries(self):
        owner = {'PGHOST': 'ep-example.test.aws.neon.tech', 'PGPORT': '5432', 'PGDATABASE': 'goldtech_synthetic',
                 'PGUSER': 'goldtech_synthetic_owner', 'PGPASSWORD': 'synthetic-secret', 'PGSSLMODE': 'verify-full',
                 'PGSSLROOTCERT': 'system', 'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable'}
        calls = []
        def collect(command, environment, limit, timeout):
            calls.append((command, environment))
            name = Path(command[0]).name
            if command[-1] == '--version': return (name + ' (PostgreSQL) 18.7').encode()
            return {'psql': b'goldtech_synthetic_owner|goldtech_synthetic|18|off',
                    'pg_dump': self.database, 'pg_dumpall': self.roles}[name]
        fake_tools = {'pg_dump': '/usr/lib/postgresql/18/bin/pg_dump',
                      'pg_dumpall': '/usr/lib/postgresql/18/bin/pg_dumpall',
                      'psql': '/usr/lib/postgresql/18/bin/psql'}
        with patch.dict(os.environ, {'SYNTHETIC_PRIVATE_TOKEN': 'do-not-inherit'}), \
                patch.object(backup, '_postgres_tools', return_value=fake_tools), \
                patch.object(backup, 'collect_bounded', side_effect=collect):
            backup.capture(owner, self.manifest, self.provider, self.archive, self.key)
        for command, environment in calls:
            self.assertFalse('SYNTHETIC_PRIVATE_TOKEN' in environment, 'unrelated secret was inherited')
            self.assertTrue(Path(command[0]).is_absolute())
            self.assertEqual(set(owner) | {'PATH', 'LC_ALL', 'PGCONNECT_TIMEOUT', 'PGAPPNAME'}, set(environment))

    def test_capture_rejects_a_key_changed_after_validation(self):
        owner = {'PGHOST': 'ep-example.test.aws.neon.tech', 'PGPORT': '5432', 'PGDATABASE': 'goldtech_synthetic',
                 'PGUSER': 'goldtech_synthetic_owner', 'PGPASSWORD': 'synthetic-secret', 'PGSSLMODE': 'verify-full',
                 'PGSSLROOTCERT': 'system', 'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable'}
        def collect(command, environment, limit, timeout):
            name = Path(command[0]).name
            if command[-1] == '--version': return (name + ' (PostgreSQL) 18.7').encode()
            if name == 'psql': return b'goldtech_synthetic_owner|goldtech_synthetic|18|off'
            if name == 'pg_dump':
                self.key.write_text(secrets.token_hex(32))
                return self.database
            return self.roles
        fake_tools = {'pg_dump': '/usr/lib/postgresql/18/bin/pg_dump',
                      'pg_dumpall': '/usr/lib/postgresql/18/bin/pg_dumpall',
                      'psql': '/usr/lib/postgresql/18/bin/psql'}
        with patch.object(backup, '_postgres_tools', return_value=fake_tools), \
                patch.object(backup, 'collect_bounded', side_effect=collect):
            with self.assertRaises(ValueError):
                backup.capture(owner, self.manifest, self.provider, self.archive, self.key)
        self.assertFalse(self.archive.exists())

    def test_capture_rejects_another_branch_even_when_the_release_binding_is_unchanged(self):
        owner = {'PGHOST': 'ep-other.test.aws.neon.tech', 'PGPORT': '5432', 'PGDATABASE': 'goldtech_synthetic',
                 'PGUSER': 'goldtech_synthetic_owner', 'PGPASSWORD': 'synthetic-secret', 'PGSSLMODE': 'verify-full',
                 'PGSSLROOTCERT': 'system', 'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable'}
        def collect(command, environment, limit, timeout):
            name = Path(command[0]).name
            if command[-1] == '--version': return (name + ' (PostgreSQL) 18.7').encode()
            return {'psql': b'goldtech_synthetic_owner|goldtech_synthetic|18|off',
                    'pg_dump': self.database, 'pg_dumpall': self.roles}[name]
        fake_tools = {'pg_dump': '/usr/lib/postgresql/18/bin/pg_dump',
                      'pg_dumpall': '/usr/lib/postgresql/18/bin/pg_dumpall',
                      'psql': '/usr/lib/postgresql/18/bin/psql'}
        with patch.object(backup, '_postgres_tools', return_value=fake_tools), \
                patch.object(backup, 'collect_bounded', side_effect=collect):
            with self.assertRaises(ValueError):
                backup.capture(owner, self.manifest, self.provider, self.archive, self.key)
        self.assertFalse(self.archive.exists())


    def test_postgres_tools_rejects_untrusted_directory(self):
        fake_dir = os.stat_result((stat.S_IFDIR | 0o777, 1, 1, 1, 0, 0, 0, 0, 0, 0))
        with patch.object(backup.os, 'stat', return_value=fake_dir):
            with self.assertRaises(ValueError):
                backup._postgres_tools()

if __name__ == '__main__': unittest.main()
