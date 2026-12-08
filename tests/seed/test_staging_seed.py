import importlib.util
import json
from pathlib import Path
import unittest
from unittest.mock import patch

script = Path(__file__).resolve().parents[2] / 'scripts' / 'seed-synthetic-staging.py'
spec = importlib.util.spec_from_file_location('staging_seed', script)
seed = importlib.util.module_from_spec(spec)
spec.loader.exec_module(seed)


class SeedSafetyTests(unittest.TestCase):
    def test_only_explicit_loopback_synthetic_target_is_accepted(self):
        stock = 'Host=127.0.0.1;Port=15432;Database=goldtech_synthetic;Username=operator;Password=local-test'
        target = '127.0.0.1:15432/goldtech_synthetic'
        self.assertEqual(seed.validate_target(stock, target)['port'], '15432')
        for connection, confirmation in [
            (stock.replace('127.0.0.1', 'db.example.com'), target),
            (stock.replace('goldtech_synthetic', 'postgres'), target),
            (stock.replace('Port=15432;', ''), target),
            (stock + ';Database=postgres', target),
            (stock, '127.0.0.1:5432/goldtech_synthetic'),
        ]:
            with self.subTest(connection=connection), self.assertRaises(ValueError):
                seed.validate_target(connection, confirmation)

    def test_neon_connection_must_match_the_resolved_direct_endpoint(self):
        host = 'ep-example.c-5.ap-southeast-1.aws.neon.tech'
        confirmation = f'{host}:5432/goldtech_synthetic'
        connection = f'Host={host};Port=5432;Database=goldtech_synthetic;Username=operator;Password="'
        with self.assertRaises(ValueError):
            seed.validate_target(connection, confirmation, neon_host=host)
        connection = connection.removesuffix('"') + 'synthetic'
        self.assertEqual(seed.validate_target(connection, confirmation, neon_host=host)['host'], host)
        for bad in (connection.replace(host, 'db.example.com'), connection.replace('5432', '15432'),
                    connection + ';SSL Mode=Disable', connection.replace(host, host + ',db.example.com')):
            with self.assertRaises(ValueError):
                seed.validate_target(bad, confirmation, neon_host=host)

    def test_neon_preflight_rejects_unrelated_labels_even_with_embedded_newlines(self):
        label = f'{seed.PREFIX}A001 Barcode scanner'
        with patch.object(seed, 'read_sql', return_value=json.dumps([label + '\n' + label])):
            with self.assertRaisesRegex(ValueError, 'unrelated'):
                seed.preflight_seed_inventory({}, synthetic_only=True)

    def test_dataset_inventory_is_stable_and_reserved(self):
        self.assertEqual(len(seed.PEOPLE), 36)
        self.assertEqual(len({name for name, _ in seed.PEOPLE}), 36)
        self.assertTrue(all(name.endswith('@goldtech.example') for name, _ in seed.PEOPLE))
        self.assertEqual(seed.TOTALS, dict(employees=36, assets=85, tickets=120, rma_cases=24))

    def test_seed_keys_are_unique_and_duplicates_stop_the_seed(self):
        self.assertEqual(seed.seed_index([{'title': 'GT-DEMO-V1-001'}, {'title': 'Other record'}], 'title'),
                         {'GT-DEMO-V1-001': {'title': 'GT-DEMO-V1-001'}})
        with self.assertRaises(ValueError):
            seed.seed_index([{'title': 'GT-DEMO-V1-001'}, {'title': 'GT-DEMO-V1-001'}], 'title')

    def test_only_the_local_cluster_and_independently_supplied_system_id_are_accepted(self):
        self.assertIsNone(seed.validate_cluster_identity(
            'goldtech-synthetic-staging', 'goldtech-synthetic-staging-v1', '1234567890', '1234567890'))
        for name, marker, actual, expected in [
            ('', '', '', '1234567890'),
            ('neon', 'goldtech-synthetic-staging-v1', '1234567890', '1234567890'),
            ('goldtech-synthetic-staging', 'production', '1234567890', '1234567890'),
            ('goldtech-synthetic-staging', 'goldtech-synthetic-staging-v1', '9876543210', '1234567890'),
            ('goldtech-synthetic-staging', 'goldtech-synthetic-staging-v1', 'not-an-id', 'not-an-id')]:
            with self.subTest(name=name, marker=marker, actual=actual), self.assertRaises(ValueError):
                seed.validate_cluster_identity(name, marker, actual, expected)

    def test_unexpected_demo_labels_fail_preflight_before_writes(self):
        labels = ['GT-DEMO-V1-001', 'GT-DEMO-V1-999']
        with self.assertRaises(ValueError):
            seed.validate_seed_inventory(labels, {'GT-DEMO-V1-001'})

    def test_unexpected_reserved_accounts_fail_before_domain_writes(self):
        with self.assertRaises(ValueError):
            seed.validate_account_names({'requester@goldtech.example', 'extra@goldtech.example'},
                                         {'requester@goldtech.example'}, require_all=True)

    def test_expected_accounts_can_be_preflighted_before_provisioning(self):
        expected = {'requester@goldtech.example', 'technician@goldtech.example'}
        self.assertIsNone(seed.validate_account_names({'requester@goldtech.example'}, expected))


if __name__ == '__main__':
    unittest.main()
