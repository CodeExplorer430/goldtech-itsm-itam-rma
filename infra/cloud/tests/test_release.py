import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

MODULE = Path(__file__).parents[1] / 'release.py'


class ReleaseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        spec = importlib.util.spec_from_file_location('release', MODULE)
        cls.release = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cls.release)

    def test_staging_requires_reviewers_and_prevents_self_review(self):
        rule = dict(type='required_reviewers', prevent_self_review=True,
                    reviewers=[dict(type='User', reviewer=dict(id=123))])
        self.release.validate_environment(dict(name='staging', protection_rules=[rule]))
        for metadata in [dict(), dict(name='staging'), dict(name='staging', protection_rules=[]),
                         dict(name='production', protection_rules=[rule])]:
            with self.assertRaises(ValueError):
                self.release.validate_environment(metadata)
        for change in [dict(reviewers=[]), dict(reviewers=None), dict(prevent_self_review=False),
                       dict(prevent_self_review='true'), dict(type='wait_timer')]:
            with self.assertRaises(ValueError):
                self.release.validate_environment(dict(name='staging', protection_rules=[rule | change]))

    def test_gate_rejects_unprotected_environment_before_ci_lookup(self):
        with patch.dict('os.environ', GH_TOKEN='synthetic-token'), patch.object(self.release, 'request', return_value=dict(name='staging', protection_rules=[])) as network:
            with self.assertRaises(ValueError):
                self.release.gate('a' * 40, '')
            network.assert_called_once_with('https://api.github.com/repos/' + self.release.REPO + '/environments/staging', 'synthetic-token')

    def test_rejects_branch_ref_and_stale_main(self):
        for sha, head in [('main', 'a' * 40), ('a' * 40, 'b' * 40)]:
            with self.assertRaises(ValueError):
                self.release.validate_revision(sha, head)
        self.release.validate_revision('a' * 40, 'a' * 40)

    def test_ci_requires_same_sha_push_success_and_no_failed_checks(self):
        sha = 'a' * 40
        run = dict(head_sha=sha, event='push', status='completed', conclusion='success')
        self.release.validate_run(run, sha)
        for change in [dict(head_sha='b' * 40), dict(event='pull_request'), dict(conclusion='failure')]:
            with self.assertRaises(ValueError):
                self.release.validate_run(run | change, sha)
        with self.assertRaises(ValueError):
            self.release.validate_checks([dict(name='api', status='completed', conclusion='failure')])
        with self.assertRaises(ValueError):
            self.release.validate_checks([])

    def test_requires_https_origin_without_credentials_or_path(self):
        for origin in ['http://example.com', 'https://user:pass@example.com', 'https://example.com/a', 'https://example.com?x=1']:
            with self.assertRaises(ValueError):
                self.release.validate_origin(origin)
        self.assertEqual(self.release.validate_origin('https://example.com'), 'https://example.com')

    def test_archive_rejects_symlinks_and_secrets(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root / 'index.html').write_text('synthetic showcase')
            archive = root.parent / (root.name + '.zip')
            try:
                self.release.package(root, archive)
                self.assertTrue(archive.exists())
                (root / '.env').write_text('private')
                with self.assertRaises(ValueError):
                    self.release.package(root, archive)
                (root / '.env').unlink()
                (root / 'link').symlink_to(root / 'index.html')
                with self.assertRaises(ValueError):
                    self.release.package(root, archive)
            finally:
                archive.unlink(missing_ok=True)

    def test_migration_requires_same_source_manual_success(self):
        sha = 'a' * 40
        run = dict(head_sha=sha, event='workflow_dispatch', status='completed', conclusion='success', path='.github/workflows/staging-migrate.yml')
        self.release.validate_migration(run, sha)
        for change in [dict(head_sha='b' * 40), dict(event='pull_request'), dict(conclusion='failure'), dict(path='other.yml')]:
            with self.assertRaises(ValueError):
                self.release.validate_migration(run | change, sha)

    def test_deploy_rejects_tampered_artifact_before_network(self):
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as folder:
            artifact = Path(folder) / 'site.zip'
            artifact.write_bytes(b'tampered')
            Path(str(artifact) + '.sha256').write_text('0' * 64)
            with patch.dict('os.environ', STAGING_ORIGIN='https://example.com'), patch.object(self.release, 'request') as network:
                with self.assertRaises(ValueError):
                    self.release.deploy(SimpleNamespace(artifact=str(artifact), provider='netlify', sha='a' * 40))
                network.assert_not_called()

    def test_render_cannot_deploy_without_target_bound_migration_contract(self):
        with self.assertRaisesRegex(ValueError, 'target-bound'):
            self.release.validate_target_binding('render')
        self.release.validate_target_binding('netlify')

    def test_netlify_requires_new_deployment_published_at_expected_origin(self):
        site = dict(ssl_url='https://example.com', published_deploy=dict(id='new-deploy'))
        self.release.validate_published_site(site, 'new-deploy', 'https://example.com')
        for changed in [dict(published_deploy=dict(id='old-deploy')), dict(published_deploy=None), dict(ssl_url='https://other.example.com')]:
            with self.assertRaises(ValueError):
                self.release.validate_published_site(site | changed, 'new-deploy', 'https://example.com')

    def test_render_requires_manual_docker_preview(self):
        service = dict(type='web_service', autoDeploy='no', repo='https://github.com/CodeExplorer430/goldtech-itsm-itam-rma', serviceDetails=dict(env='docker'))
        self.release.validate_render(service)
        for change in [dict(autoDeploy='yes'), dict(type='cron_job'), dict(repo='https://github.com/other/repo')]:
            with self.assertRaises(ValueError):
                self.release.validate_render(service | change)


if __name__ == '__main__':
    unittest.main()
