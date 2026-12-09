import hashlib
import io
import json
from datetime import datetime, timezone
import unittest
import unittest.mock
import zipfile

from infra.cloud import migration_artifact as evidence


class MigrationArtifactTests(unittest.TestCase):
    def test_authenticated_run_and_exact_artifact_are_required(self):
        now = datetime(2026, 12, 9, tzinfo=timezone.utc)
        sha = 'a' * 40
        target = dict(lane='durable', source_sha=sha, image_digest='sha256:' + 'b' * 64,
                      service_id='srv-test', project_id='synthetic-test', branch_id='br-test',
                      database='goldtech_synthetic', migration_ids=['20260101_Initial'])
        proof = target | dict(run_id=80, run_attempt=1, deployment_run_id=90,
                              backup_sha256='c' * 64, restore_verified=True,
                              runtime_grants_verified=True)

        def download(manifest):
            archive = io.BytesIO()
            with zipfile.ZipFile(archive, 'w') as output:
                output.writestr('migration-evidence.json', json.dumps(manifest))
            return archive.getvalue()

        run = dict(id=80, workflow_id=7, head_branch='main', head_sha=sha,
                   event='workflow_dispatch', status='completed', conclusion='success',
                   run_attempt=1, updated_at=now.isoformat(), repository={'id': 9},
                   head_repository={'id': 9}, path='.github/workflows/staging-migrate.yml')

        def verify(changed_run=run, manifest=proof, tamper=False, old=False, deploy=90, attempt=1,
                   disposable=False, current_sha=sha, encrypted=False):
            archive = download(manifest)
            if encrypted:
                # Mark the central directory entry encrypted without exposing a password.
                at = archive.index(b"PK\x01\x02") + 8
                archive = archive[:at] + bytes([archive[at] | 1]) + archive[at + 1:]
            artifact = dict(id=101, name='migration-evidence-80-1', expired=False,
                            size_in_bytes=len(archive), created_at=now.isoformat(),
                            digest='sha256:' + hashlib.sha256(archive).hexdigest(),
                            workflow_run=dict(id=80, repository_id=9, head_repository_id=9,
                                              head_branch='main', head_sha=sha))
            records = {'': {'id': 9}, '/git/ref/heads/main': {'object': {'sha': current_sha}}, '/actions/workflows/staging-migrate.yml': {'id': 7},
                       '/actions/runs/80': changed_run,
                       '/actions/runs/80/artifacts?per_page=100':
                           dict(total_count=1, artifacts=[artifact])}
            with unittest.mock.patch.object(evidence, 'api', side_effect=records.__getitem__), \
                 unittest.mock.patch.object(evidence, 'download_archive', return_value=archive + (b'x' if tamper else b'')):
                if disposable:
                    return evidence.verify_disposable(80, sha, now)
                return evidence.verify(80, target, deploy, attempt,
                                       now.replace(day=11) if old else now)

        self.assertEqual(proof, verify())
        disposable = proof | dict(lane='disposable', image_config_digest=target['image_digest'])
        self.assertEqual(disposable, verify(disposable=True, manifest=disposable))
        for args in (dict(manifest=disposable | dict(backup_sha256='')),
                     dict(current_sha='e' * 40), dict(encrypted=True)):
            with self.subTest(disposable=args), self.assertRaises(ValueError):
                verify(**(dict(disposable=True, manifest=disposable) | args))
        for change in [{'workflow_id': 8}, {'head_sha': 'd' * 40}, {'conclusion': 'failure'},
                       {'status': 'in_progress'}, {'run_attempt': 2}, {'repository': {'id': 10}}]:
            with self.subTest(run=change), self.assertRaises(ValueError):
                verify(changed_run=run | change)
        for change in [{'branch_id': 'br-other'}, {'database': 'other'}, {'image_digest': 'bad'},
                       {'backup_sha256': ''}, {'restore_verified': False},
                       {'runtime_grants_verified': False}, {'lane': 'disposable'}]:
            with self.subTest(proof=change), self.assertRaises(ValueError):
                verify(manifest=proof | change)
        for args in [dict(tamper=True), dict(old=True), dict(deploy=91), dict(attempt=2)]:
            with self.subTest(args=args), self.assertRaises(ValueError):
                verify(**args)

    def test_disposable_proof_cannot_be_used_as_durable_or_skip_checks(self):
        sha = 'a' * 40
        proof = dict(lane='disposable', source_sha=sha, database='goldtech_synthetic',
                     run_id=80, run_attempt=1, restore_verified=True, runtime_grants_verified=True,
                     image_config_digest='sha256:' + 'b' * 64, backup_sha256='c' * 64,
                     migration_ids=['20260101_Initial'])
        with unittest.mock.patch.object(evidence, 'read_rehearsal', return_value=proof):
            self.assertEqual(proof, evidence.verify_disposable(80, sha))
            durable = dict(lane='durable', source_sha=sha, database='goldtech_synthetic',
                           service_id='srv-test', project_id='synthetic-project', branch_id='br-test',
                           image_digest=proof['image_config_digest'], migration_ids=proof['migration_ids'])
            with self.assertRaises(ValueError):
                evidence.verify(80, durable, 90, 1)
        for change in (dict(lane='durable'), dict(image_config_digest='bad'),
                       dict(restore_verified=False), dict(runtime_grants_verified=False),
                       dict(migration_ids=[]), dict(source_sha='b' * 40)):
            with self.subTest(change=change), unittest.mock.patch.object(
                    evidence, 'read_rehearsal', return_value=proof | change), self.assertRaises(ValueError):
                evidence.verify_disposable(80, sha)
