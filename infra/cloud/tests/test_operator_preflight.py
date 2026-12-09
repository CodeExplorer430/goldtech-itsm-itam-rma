import unittest
from unittest.mock import patch

from infra.cloud import operator_preflight as operator


class OperatorPreflightTests(unittest.TestCase):
    def test_requires_strict_actions_checks_without_bypass(self):
        metadata = dict(name='main-quality-gates', target='branch',
                        enforcement='active', bypass_actors=[])
        rules = [dict(type=kind, ruleset_id=operator.RULESET)
                 for kind in ('pull_request', 'non_fast_forward', 'deletion')]
        checks = dict(strict_required_status_checks_policy=True, required_status_checks=[
            dict(context=name, integration_id=operator.GITHUB_ACTIONS_APP_ID)
            for name in ('repository', 'api', 'windows')])
        rules.append(dict(type='required_status_checks', ruleset_id=operator.RULESET,
                          parameters=checks))
        with patch.object(operator, 'request', side_effect=[metadata, rules]):
            operator.verify_protection('test-token')
        for invalid in (
            checks | dict(strict_required_status_checks_policy=False),
            checks | dict(required_status_checks=[dict(context='api', integration_id=2)]),
        ):
            with patch.object(operator, 'request', side_effect=[
                    metadata, rules[:-1] + [rules[-1] | dict(parameters=invalid)]]):
                with self.assertRaises(ValueError):
                    operator.verify_protection('test-token')
        with patch.object(operator, 'request', return_value=metadata | dict(bypass_actors=[{}])):
            with self.assertRaises(ValueError):
                operator.verify_protection('test-token')

    def test_rejects_default_or_expiring_branch(self):
        _, branch, _ = operator.TARGET.split('/')
        ready = dict(id=branch, name='goldtech-synthetic-staging',
                     default=False, current_state='ready')
        project = dict(project=dict(region_id='aws-ap-southeast-1'))
        with (patch.object(operator, 'verify_protection'),
              patch.object(operator, 'verify_main'),
              patch.object(operator, 'resolve') as resolve):
            for change in ({}, {'default': True}, {'expires_at': '2026-12-31T00:00:00Z'}):
                with patch.object(operator, 'neon_get', side_effect=[dict(branch=ready | change), project]):
                    if change:
                        with self.assertRaises(ValueError):
                            operator.preflight('a' * 40, 'test-token')
                    else:
                        self.assertEqual(operator.preflight('a' * 40, 'test-token')['stage'],
                                         'read_only_preflight')
                resolve.assert_called_with(operator.TARGET, operator.TARGET)

    def test_cli_requires_and_verifies_the_rehearsal_run(self):
        from contextlib import redirect_stderr, redirect_stdout
        from io import StringIO
        import sys

        sha = 'a' * 40
        argv = ['operator_preflight', '--sha', sha]
        with patch.object(sys, 'argv', argv), redirect_stderr(StringIO()):
            with self.assertRaises(SystemExit) as missing:
                operator.main()
            self.assertEqual(2, missing.exception.code)

        with (patch.object(sys, 'argv', argv + ['--rehearsal-run', '80']),
              patch.dict('os.environ', GH_TOKEN='test-token'),
              patch.object(operator, 'preflight', return_value={}),
              patch.object(operator, 'verify_disposable', return_value={'run_id': 80}) as verify,
              redirect_stdout(StringIO()) as output):
            self.assertEqual(0, operator.main())
            verify.assert_called_once_with(80, sha)
            self.assertIn('"disposable_rehearsal"', output.getvalue())
            verify.side_effect = RuntimeError('encrypted archive')
            with redirect_stderr(StringIO()) as error:
                self.assertEqual(1, operator.main())
            self.assertIn('Operator preflight failed', error.getvalue())
