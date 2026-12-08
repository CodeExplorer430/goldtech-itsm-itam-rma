from pathlib import Path
import sys
import unittest
from unittest.mock import Mock

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'scripts'))
from seed_neon_target import resolve, verify_database


PROJECT, BRANCH, DATABASE = 'example-project-123', 'br-review-123', 'goldtech_synthetic'
APPROVED = f'{PROJECT}/{BRANCH}/{DATABASE}'
HOST = 'ep-example.c-5.ap-southeast-1.aws.neon.tech'
PATH = f'/projects/{PROJECT}'
BRANCH_PATH = f'{PATH}/branches/{BRANCH}'
MIGRATIONS = ['20260101000000_Initial']


class NeonSeedTests(unittest.TestCase):
    def setUp(self):
        self.metadata = {
            PATH: {'project': {'id': PROJECT, 'pg_version': 18}},
            f'{BRANCH_PATH}/endpoints': {'endpoints': [
                dict(host=HOST, project_id=PROJECT, branch_id=BRANCH, type='read_write')
            ]},
            f'{BRANCH_PATH}/databases/{DATABASE}': {'database': dict(name=DATABASE, branch_id=BRANCH)},
        }
        self.lookup = Mock(side_effect=self.metadata.__getitem__)

    def test_resolves_direct_endpoint_from_authenticated_target(self):
        self.assertEqual((HOST, f'goldtech-neon-synthetic-v1/{APPROVED}'),
                         resolve(APPROVED, APPROVED, self.lookup))

    def test_requires_one_explicit_approved_target_before_lookup(self):
        for selected, approved in ((APPROVED, ''), (APPROVED + '/extra', APPROVED + '/extra'),
                                   (APPROVED, APPROVED.replace(BRANCH, 'br-other'))):
            with self.subTest(selected=selected), self.assertRaises(ValueError):
                resolve(selected, approved, self.lookup)
        self.lookup.assert_not_called()

    def test_rejects_mismatched_provider_project_branch_database_and_host(self):
        for path, section, field, value in [
            (PATH, 'project', 'pg_version', 17),
            (PATH, 'project', 'id', 'another-project'),
            (f'{BRANCH_PATH}/endpoints', 'endpoints', 'branch_id', 'br-other'),
            (f'{BRANCH_PATH}/endpoints', 'endpoints', 'host', 'ep-example-pooler.aws.neon.tech'),
            (f'{BRANCH_PATH}/databases/{DATABASE}', 'database', 'name', 'other'),
        ]:
            record = self.metadata[path][section]
            record = record[0] if isinstance(record, list) else record
            old, record[field] = record[field], value
            with self.subTest(field=field), self.assertRaises(ValueError):
                resolve(APPROVED, APPROVED, self.lookup)
            record[field] = old

    def test_requires_both_database_markers_and_exact_ef_history(self):
        marker = f'goldtech-neon-synthetic-v1/{APPROVED}'
        read = Mock(side_effect=[f'18|operator|{DATABASE}|{marker}',
                                 f'18|goldtech_runtime|{DATABASE}|{marker}', MIGRATIONS[0]])
        verify_database(read, dict(username='operator'), dict(username='goldtech_runtime'),
                        marker, MIGRATIONS)
        for migration, runtime, history in [
            ('missing', marker, MIGRATIONS[0]),
            (marker, 'wrong-branch', MIGRATIONS[0]),
            (marker, marker, ''),
            (marker, marker, MIGRATIONS[0] + '\n20260201000000_Extra'),
        ]:
            read = Mock(side_effect=[f'18|operator|{DATABASE}|{migration}',
                                     f'18|goldtech_runtime|{DATABASE}|{runtime}', history])
            with self.subTest(history=history, runtime=runtime), self.assertRaises(ValueError):
                verify_database(read, dict(username='operator'), dict(username='goldtech_runtime'),
                                marker, MIGRATIONS)
