import importlib.util
from pathlib import Path
import tempfile
from unittest.mock import patch
import unittest

spec = importlib.util.spec_from_file_location(
    "neon_operations", Path(__file__).parents[1] / "neon-operations.py"
)
ops = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ops)


class NeonTargets(unittest.TestCase):
    def test_only_unexpired_rehearsal_children_are_eligible(self):
        branch = dict(id="br-example", parent_id=ops.DURABLE, name=ops.PREFIX + "example",
                      expires_at="2099-01-01T00:00:00Z")
        ops.verify_branch(branch, branch["id"])
        self.assertEqual(ops.DURABLE, "br-cold-surf-bi7vni8w")
        for bad in ({"id": ops.DURABLE}, {"id": "br-billowing-bar-bi2x7s9z"},
                    {"parent_id": "br-billowing-bar-bi2x7s9z"}, {"parent_id": None}, {"name": "production"},
                    {"expires_at": None}, {"expires_at": "2020-01-01T00:00:00Z"}):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                ops.verify_branch(branch | bad, (branch | bad)["id"])

    def test_connection_is_bound_to_discovered_host_role_and_database(self):
        host = "ep-example.ap-southeast-1.aws.neon.tech"
        url = f"postgresql://{ops.OWNER}:example@{host}/{ops.DATABASE}?sslmode=require"
        cfg = ops.connection(url, host, ops.OWNER)
        self.assertEqual("verify-full", cfg["PGSSLMODE"])
        self.assertEqual("require", cfg["PGCHANNELBINDING"])
        for bad in (url.replace(host, "example.invalid"), url.replace(ops.DATABASE, "postgres"),
                    url.replace(ops.OWNER, "other"), url.replace(host, host + ":1234")):
            with self.assertRaises(ValueError):
                ops.connection(bad, host, ops.OWNER)

    def test_empty_database_guard_counts_non_system_tables(self):
        with patch.object(ops, "sql", return_value="") as query:
            ops.require_empty_database({})
        statement = query.call_args.args[1]
        self.assertIn("pg_class", statement)
        self.assertIn("pg_largeobject_metadata", statement)
        self.assertIn("c.relkind = 'S'", statement)
        self.assertIn("c.relkind = 'f'", statement)
        self.assertIn("c.relkind IN ('r', 'p', 'm')", statement)
        self.assertIn("count(*)", statement)
        self.assertIn("RAISE EXCEPTION", statement)
        self.assertIn("n.nspname !~ '^pg_'", statement)
        self.assertLess(statement.index("c.relkind = 'f'"), statement.index("FOR relation"))

    def test_rehearsal_rejects_nonempty_source_before_backup(self):
        branch = dict(id="br-example", parent_id=ops.DURABLE, name=ops.PREFIX + "example",
                      expires_at="2099-01-01T00:00:00Z")
        project = dict(id=ops.PROJECT, pg_version=18, region_id="aws-ap-southeast-1")
        endpoints = {"endpoints": [dict(branch_id=branch["id"], type="read_write",
                                         host="ep-example.ap-southeast-1.aws.neon.tech")]}
        args = type("Args", (), {"branch": branch["id"], "backup_directory": Path("/tmp"),
                                  "image": "registry.example/api@sha256:" + "a" * 64,
                                  "dll": None})()
        def query(*_, **__):
            raise ops.RehearsalError("nonempty")

        with tempfile.TemporaryDirectory() as directory:
            with (patch.object(ops, "neon", side_effect=[project, branch, endpoints]),
                  patch.object(ops, "credentials", return_value={}),
                  patch.object(ops, "sql", side_effect=["goldtech_synthetic|goldtech_synthetic_owner|180007|off", "t", query]),
                  patch.object(ops, "eligible_backup_directory", return_value=Path(directory)),
                  patch.object(ops, "require_empty_database", create=True,
                               side_effect=ops.RehearsalError("nonempty")),
                  patch.object(ops, "backup_restore", side_effect=ops.RehearsalError("backup reached")) as backup):
                with self.assertRaises(ops.RehearsalError):
                    ops.rehearse(args)
            backup.assert_not_called()

    def check_restore_cleanup(self, failed_at=None, *, verify_data=False):
        container_id = "a" * 64
        commands = []

        def fake_run(command, label, **kwargs):
            commands.append(command)
            if command[:2] == ["pg_dump", "--version"]:
                return b"pg_dump (PostgreSQL) 18.4\n"
            if command[:2] == ["pg_dump", "--data-only"]:
                return b"INSERT INTO example VALUES (1);"
            if command and command[0] == "pg_dump":
                return b"dump"
            if command and command[0] == "gpg":
                return b"dump"
            if command[:2] == ["docker", "create"]:
                if failed_at == "create":
                    raise ops.RehearsalError("creation interrupted")
                return (container_id + "\n").encode()
            if command[:2] == ["docker", "ps"]:
                self.assertIn("label=org.goldtech.restore-run=", command[-1])
                return (container_id + "\n").encode()
            if command[:2] == ["docker", "start"] and failed_at == "start":
                raise ops.RehearsalError("start failed")
            if command[:3] == ["docker", "exec", "-i"] and "pg_isready" in command:
                return b""
            if command[:3] == ["docker", "exec", "-i"] and "--data-only" in command:
                return b"INSERT INTO example VALUES (2);" if failed_at == "data" else b"INSERT INTO example VALUES (1);"
            if command[:3] == ["docker", "exec", "-i"] and "pg_dump" in command:
                return b"schema"
            return b""

        with tempfile.TemporaryDirectory() as directory, \
                patch.object(ops, "run", side_effect=fake_run), \
                patch.object(ops, "snapshot", return_value=([b"schema"], "")), \
                patch.object(ops, "dump_scopes", return_value=[]):
            root = Path(directory)
            archive_dir = root / "archives"; archive_dir.mkdir(mode=0o700)
            key_dir = root / "keys"; key_dir.mkdir(mode=0o700)
            archive = archive_dir / "backup"
            passphrase = key_dir / "passphrase"
            passphrase.write_text("a" * 64)
            passphrase.chmod(0o600)
            if failed_at:
                with self.assertRaises(ops.RehearsalError):
                    ops.backup_restore({}, archive, passphrase, verify_data=verify_data)
            else:
                ops.backup_restore({}, archive, passphrase, verify_data=verify_data)

        cleanup = next(command for command in commands if command[:3] == ["docker", "rm", "-fv"])
        self.assertEqual(["docker", "rm", "-fv", container_id], cleanup)
        self.assertNotIn("goldtech-neon-restore-", cleanup)
        if verify_data:
            self.assertEqual(sum("--data-only" in command for command in commands), 2)

    def test_restore_validates_data_match_and_rejects_mismatch(self):
        self.check_restore_cleanup(verify_data=True)
        self.check_restore_cleanup("data", verify_data=True)



    def test_restore_cleanup_removes_anonymous_volumes_by_immutable_id(self):
        for stage in (None, "create", "start"):
            with self.subTest(stage=stage):
                self.check_restore_cleanup(stage)
