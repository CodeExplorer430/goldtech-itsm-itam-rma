import importlib.util
from pathlib import Path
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
        for bad in ({"id": ops.DURABLE}, {"parent_id": None}, {"name": "production"},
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
