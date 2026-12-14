import importlib.util
import json
from pathlib import Path
import subprocess
import sys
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
        policy = dict(protected_branches=False, custom_branch_policies=True)
        main_only = [dict(name='main', type='branch')]
        valid_env = dict(name='staging', can_admins_bypass=False,
                         protection_rules=[rule], deployment_branch_policy=policy)
        self.release.validate_environment(valid_env, branch_policies=main_only)
        for metadata in [dict(), dict(name='staging'), dict(name='staging', protection_rules=[]),
                         dict(name='production', can_admins_bypass=False, protection_rules=[rule],
                              deployment_branch_policy=policy)]:
            with self.assertRaises(ValueError):
                self.release.validate_environment(metadata, branch_policies=main_only)
        for change in [dict(reviewers=[]), dict(reviewers=None), dict(prevent_self_review=False),
                       dict(prevent_self_review='true'), dict(type='wait_timer')]:
            with self.assertRaises(ValueError):
                self.release.validate_environment(
                    valid_env | dict(protection_rules=[rule | change]),
                    branch_policies=main_only,
                )

    def test_staging_rejects_admin_bypass_and_non_main_branch_policies(self):
        rule = dict(type='required_reviewers', prevent_self_review=True,
                    reviewers=[dict(type='User', reviewer=dict(id=123))])
        policy = dict(protected_branches=False, custom_branch_policies=True)
        valid_env = dict(name='staging', can_admins_bypass=False,
                         protection_rules=[rule], deployment_branch_policy=policy)
        main_only = [dict(name='main', type='branch')]
        for bad_bypass in (True, None, 'false', 0):
            with self.subTest(can_admins_bypass=bad_bypass), self.assertRaisesRegex(ValueError, 'bypass'):
                self.release.validate_environment(valid_env | dict(can_admins_bypass=bad_bypass),
                                                  branch_policies=main_only)
        for bad_policy in (
            None,
            dict(protected_branches=True, custom_branch_policies=False),
            dict(protected_branches=False, custom_branch_policies=False),
            dict(protected_branches=True, custom_branch_policies=True),
        ):
            with self.subTest(deployment_branch_policy=bad_policy), self.assertRaisesRegex(ValueError, 'branch'):
                self.release.validate_environment(valid_env | dict(deployment_branch_policy=bad_policy),
                                                  branch_policies=main_only)
        for bad_branches in (
            None,
            [],
            [dict(name='develop', type='branch')],
            [dict(name='release/*', type='branch')],
            [dict(name='*', type='branch')],
            [dict(name='main', type='tag')],
            [dict(name='main', type='branch'), dict(name='staging', type='branch')],
        ):
            with self.subTest(branch_policies=bad_branches), self.assertRaisesRegex(ValueError, 'main'):
                self.release.validate_environment(valid_env, branch_policies=bad_branches)

    def test_gate_fetches_and_enforces_deployment_branch_policies(self):
        rule = dict(type='required_reviewers', prevent_self_review=True,
                    reviewers=[dict(type='User', reviewer=dict(id=123))])
        valid_env = dict(
            name='staging',
            can_admins_bypass=False,
            protection_rules=[rule],
            deployment_branch_policy=dict(protected_branches=False, custom_branch_policies=True),
        )
        base = 'https://api.github.com/repos/' + self.release.REPO + '/environments/staging'
        with patch.dict('os.environ', GH_TOKEN='synthetic-token'), \
                patch.object(self.release, 'verify_main') as verify_main, \
                patch.object(self.release, 'request', side_effect=[
                    valid_env,
                    dict(total_count=1, branch_policies=[dict(name='develop', type='branch')]),
                ]) as network:
            with self.assertRaisesRegex(ValueError, 'main'):
                self.release.gate('a' * 40)
            verify_main.assert_not_called()
            self.assertEqual(2, network.call_count)
            self.assertEqual(base + '/deployment-branch-policies?per_page=100', network.call_args_list[1].args[0])

        for bad_count in (
            dict(total_count=2, branch_policies=[dict(name='main', type='branch')]),
            dict(branch_policies=[dict(name='main', type='branch')]),
            dict(total_count=True, branch_policies=[dict(name='main', type='branch')]),
        ):
            with self.subTest(bad_count=bad_count), \
                    patch.dict('os.environ', GH_TOKEN='synthetic-token'), \
                    patch.object(self.release, 'verify_main') as verify_main, \
                    patch.object(self.release, 'request', side_effect=[valid_env, bad_count]):
                with self.assertRaisesRegex(ValueError, 'paginated|mismatch'):
                    self.release.gate('a' * 40)
                verify_main.assert_not_called()

        with patch.dict('os.environ', GH_TOKEN='synthetic-token'), \
                patch.object(self.release, 'verify_main') as verify_main, \
                patch.object(self.release, 'request', side_effect=[
                    valid_env,
                    dict(total_count=1, branch_policies=[dict(name='main', type='branch')]),
                ]):
            self.release.gate('a' * 40)
            verify_main.assert_called_once_with('a' * 40, 'synthetic-token')

    def test_free_render_blueprint_does_not_claim_platform_ip_restriction(self):
        blueprint = (Path(__file__).parents[1] / 'render.yaml').read_text()
        self.assertIn('plan: free', blueprint)
        self.assertNotIn('ipAllowList:', blueprint)

    def test_render_operator_files_do_not_require_a_proxy_address(self):
        root = Path(__file__).resolve().parents[3]
        for filename in ('infra/cloud/start-render.sh', 'infra/cloud/render.yaml',
                         'docs/operations/cloud-staging.md'):
            with self.subTest(file=filename):
                self.assertNotIn('ProxyAddress', (root / filename).read_text())

    def test_gate_rejects_unprotected_environment_before_ci_lookup(self):
        with patch.dict('os.environ', GH_TOKEN='synthetic-token'), patch.object(self.release, 'request', return_value=dict(name='staging', protection_rules=[])) as network:
            with self.assertRaises(ValueError):
                self.release.gate('a' * 40)
            network.assert_called_once_with('https://api.github.com/repos/' + self.release.REPO + '/environments/staging', 'synthetic-token')

    def test_rejects_branch_ref_and_stale_main(self):
        for sha, head in [('main', 'a' * 40), ('a' * 40, 'b' * 40)]:
            with self.assertRaises(ValueError):
                self.release.validate_revision(sha, head)
        self.release.validate_revision('a' * 40, 'a' * 40)

    def test_rejects_missing_required_check_when_another_check_succeeded(self):
        with self.assertRaisesRegex(ValueError, 'windows'):
            self.release.validate_checks([
                dict(id=1, name='api', head_sha='a' * 40, app=dict(id=15368),
                     status='completed', conclusion='success'),
            ], 'a' * 40, ('api', 'windows'))

    def test_workflow_run_is_bound_to_main_branch_and_push_event(self):
        sha = 'a' * 40
        path = '.github/workflows/dotnet.yml'
        run = dict(head_sha=sha, head_branch='main', event='push', path=path,
                   status='completed', conclusion='success')
        self.release.validate_run(run, sha, 'dotnet.yml')
        for change in [dict(head_sha='b' * 40), dict(head_branch='feature'),
                       dict(event='pull_request'), dict(path='.github/workflows/composite.yml'),
                       dict(status='in_progress'), dict(conclusion='skipped'),
                       dict(conclusion='failure')]:
            with self.subTest(change=change), self.assertRaisesRegex(ValueError, 'dotnet.yml'):
                self.release.validate_run(run | change, sha, 'dotnet.yml')

    def test_checks_require_latest_named_github_actions_results(self):
        sha = 'a' * 40
        check = dict(id=1, name='windows', head_sha=sha, app=dict(id=15368),
                     status='completed', conclusion='success')
        optional = check | dict(name='Optional composite job', conclusion='skipped')
        self.release.validate_checks([check, optional], sha, ('windows',))
        for checks in [
            [],
            [check | dict(app=dict(id=1))],
            [check | dict(head_sha='b' * 40)],
            [check, check | dict(id=2, conclusion='failure')],
            [check, check | dict(id=2, conclusion='skipped')],
            [check, check | dict(id=2, status='in_progress', conclusion=None)],
        ]:
            with self.subTest(checks=checks), self.assertRaisesRegex(ValueError, 'windows'):
                self.release.validate_checks(checks, sha, ('windows',))

    def test_main_verification_requires_every_push_workflow_and_mandatory_job(self):
        sha = 'a' * 40
        jobs = {
            'bootstrap.yml': ['repository'],
            'dotnet.yml': ['api', 'Backend compilation and PostgreSQL integration (merge)'],
            'clients.yml': [
                'windows',
                'Windows desktop unit tests',
                'Windows WPF compilation (no UI test)',
                'Linux desktop API PostgreSQL integration',
                'React TypeScript build and Vitest unit tests',
                'Flutter analyzer and widget tests (no device test)',
                'Automated Windows smoke (not interactive acceptance)',
            ],
            'backend-evidence.yml': ['AI qualification harness and generated contract fixtures'],
            'staging-validation.yml': ['configuration'],
        }
        suite_ids = {workflow: i for i, workflow in enumerate(jobs, start=1)}
        returned_jobs = {suite_ids[workflow]: names[:] for workflow, names in jobs.items()}
        missing_workflow = None
        returned_head = sha
        ref_lookups = 0
        move_main_after_lookup = False

        def network(url, token):
            self.assertEqual(token, 'synthetic-token')
            path = url.split('/repos/' + self.release.REPO, 1)[1]
            if path == '/git/ref/heads/main':
                nonlocal ref_lookups
                ref_lookups += 1
                head = 'b' * 40 if move_main_after_lookup and ref_lookups > 1 else returned_head
                return dict(object=dict(sha=head))
            if path.startswith('/actions/workflows/'):
                workflow, query = path.removeprefix('/actions/workflows/').split('/runs?')
                self.assertEqual(query, f'branch=main&event=push&head_sha={sha}&per_page=1')
                runs = [dict(head_sha=sha, head_branch='main', event='push',
                             path='.github/workflows/' + workflow, status='completed',
                             conclusion='success', check_suite_id=suite_ids[workflow])]
                return dict(workflow_runs=[] if missing_workflow == workflow else runs)
            if path.startswith('/check-suites/'):
                suite_id, query = path.removeprefix('/check-suites/').split('/check-runs?')
                self.assertEqual(query, 'filter=all&per_page=100&page=1')
                checks = [dict(id=i, name=name, head_sha=sha, app=dict(id=15368),
                               status='completed', conclusion='success')
                          for i, name in enumerate(returned_jobs[int(suite_id)], start=1)]
                return dict(check_runs=checks)
            self.fail(f'unexpected lookup: {path}')

        with patch.object(self.release, 'request', side_effect=network):
            self.release.verify_main(sha, 'synthetic-token')
            for missing_workflow in jobs:
                with self.subTest(missing_workflow=missing_workflow), self.assertRaisesRegex(ValueError, missing_workflow):
                    self.release.verify_main(sha, 'synthetic-token')
            missing_workflow = None
            mobile = 'Flutter analyzer and widget tests (no device test)'
            returned_jobs[suite_ids['clients.yml']].remove(mobile)
            with self.assertRaisesRegex(ValueError, 'Flutter analyzer'):
                self.release.verify_main(sha, 'synthetic-token')
            returned_jobs[suite_ids['clients.yml']].append(mobile)
            ref_lookups = 0
            move_main_after_lookup = True
            with self.assertRaisesRegex(ValueError, 'exact current main'):
                self.release.verify_main(sha, 'synthetic-token')
            self.assertEqual(ref_lookups, 2)
            move_main_after_lookup = False
            returned_head = 'b' * 40
            with self.assertRaisesRegex(ValueError, 'exact current main'):
                self.release.verify_main(sha, 'synthetic-token')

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

    def test_fabricated_render_evidence_cannot_pass_cli(self):
        sha = 'a' * 40
        target = dict(source_sha=sha, image_digest='sha256:' + 'b' * 64,
                      service_id='srv-fake123', project_id='fake-project-123',
                      branch_id='br-fake123', database='goldtech_synthetic')
        proof = target | dict(run_id=1, postgres_major=18, backup_sha256='c' * 64,
                              restore_verified=True, runtime_grants_verified=True,
                              migrations_verified=True)
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            target_file, proof_file = root / 'target.json', root / 'proof.json'
            target_file.write_text(json.dumps(target))
            proof_file.write_text(json.dumps(proof))
            result = subprocess.run(
                [sys.executable, str(MODULE), 'check-render-evidence', '--sha', sha,
                 '--provider', 'render', '--migration-run', '1', '--migration-evidence',
                 str(proof_file), '--render-target', str(target_file)],
                capture_output=True, text=True)
        self.assertNotEqual(0, result.returncode)
        self.assertIn('invalid choice', result.stderr)

    def test_deploy_rejects_tampered_artifact_before_network(self):
        from types import SimpleNamespace
        with tempfile.TemporaryDirectory() as folder:
            artifact = Path(folder) / 'site.zip'
            artifact.write_bytes(b'tampered')
            Path(str(artifact) + '.sha256').write_text('0' * 64)
            with patch.object(self.release, 'request') as network:
                with self.assertRaises(ValueError):
                    self.release.deploy(SimpleNamespace(artifact=str(artifact), provider='vercel', sha='a' * 40))
                network.assert_not_called()

    def test_render_cannot_deploy_without_target_bound_migration_contract(self):
        with self.assertRaisesRegex(ValueError, 'target-bound'):
            self.release.validate_target_binding('render')
        self.release.validate_target_binding('vercel')

    def test_request_retries_only_idempotent_gets_on_transient_errors(self):
        import urllib.error
        from unittest.mock import MagicMock
        resp = MagicMock()
        resp.__enter__.return_value = resp
        resp.__exit__.return_value = False
        resp.headers = {'Content-Type': 'application/json'}
        resp.read.return_value = b'{"ok":true}'
        opener = MagicMock()
        opener.open.side_effect = [urllib.error.URLError('timeout'), resp]
        with patch.object(self.release.urllib.request, 'build_opener', return_value=opener), \
                patch.object(self.release.time, 'sleep'):
            self.assertEqual({'ok': True}, self.release.request('https://api.example/x'))
            self.assertEqual(2, opener.open.call_count)
            self.assertEqual(self.release.CONTROL_PLANE_TIMEOUT_SECONDS, opener.open.call_args.kwargs['timeout'])
            opener.open.reset_mock()
            opener.open.side_effect = urllib.error.URLError('timeout')
            with self.assertRaises(urllib.error.URLError):
                self.release.request('https://api.example/x', data={'k': 'v'},
                                     timeout=self.release.ARTIFACT_UPLOAD_TIMEOUT_SECONDS)
            self.assertEqual(1, opener.open.call_count)
            self.assertEqual(self.release.ARTIFACT_UPLOAD_TIMEOUT_SECONDS, opener.open.call_args.kwargs['timeout'])

    def test_request_enforces_limit_plus_one_truncation_detection(self):
        from unittest.mock import MagicMock
        limit = self.release.MAX_RESPONSE_BYTES
        resp = MagicMock()
        resp.__enter__.return_value = resp
        resp.__exit__.return_value = False
        resp.headers = {'Content-Type': 'application/octet-stream'}
        resp.read.return_value = b'a' * (limit + 1)
        opener = MagicMock()
        opener.open.return_value = resp
        with patch.object(self.release.urllib.request, 'build_opener', return_value=opener):
            with self.assertRaisesRegex(ValueError, 'exceeded'):
                self.release.request('https://api.example/oversized')
            resp.read.assert_called_once_with(limit + 1)
            self.assertEqual(1, opener.open.call_count)

            resp.read.reset_mock()
            resp.read.return_value = b'b' * limit
            payload = self.release.request('https://api.example/exact-limit')
            self.assertEqual(limit, len(payload))
            resp.read.assert_called_once_with(limit + 1)

    def test_staging_deploy_workflow_pins_aligned_upload_artifact_and_guards_portal_url(self):
        root = Path(__file__).resolve().parents[3]
        workflow = (root / '.github/workflows/staging-deploy.yml').read_text()
        self.assertIn('actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9', workflow)
        self.assertNotIn('ea165f8d65b6e75b540449e92b4886f43607fa02', workflow)
        self.assertIn('VITE_PORTAL_URL: ${{ vars.VITE_PORTAL_URL }}', workflow)

    def test_tls_context_enforces_strict_verification_and_tls12_minimum(self):
        import ssl
        ctx = self.release.tls_context()
        self.assertEqual(ssl.CERT_REQUIRED, ctx.verify_mode)
        self.assertTrue(ctx.check_hostname)
        self.assertGreaterEqual(ctx.minimum_version, ssl.TLSVersion.TLSv1_2)


if __name__ == '__main__':
    unittest.main()
