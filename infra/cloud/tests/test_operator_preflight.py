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
