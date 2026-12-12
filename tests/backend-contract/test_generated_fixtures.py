"""Validate captured wire evidence, including privacy and preserved report boundaries."""
import hashlib
import json
from pathlib import Path
import re
import unittest
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[2]


class GeneratedFixtureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.contract = json.loads((ROOT / 'docs/api/openapi-v1.json').read_text())
        cls.capture = json.loads((ROOT / 'docs/api/generated/runtime-fixtures.json').read_text())

    def test_provenance_matches_contract_and_generator(self):
        for key, path in [('schemaDigestSha256', 'docs/api/openapi-v1.json'), ('generatorSha256', 'scripts/generate-integration-fixtures.py')]:
            self.assertEqual(hashlib.sha256((ROOT / path).read_bytes()).hexdigest(), self.capture['provenance'][key])
        self.assertEqual(44, len(self.contract['paths']))

    def test_captured_routes_exist_and_credentials_are_absent(self):
        paths = {re.sub(r'\\\{[^}]+\\\}', '[^/]+', re.escape(path)): operations for path, operations in self.contract['paths'].items()}
        for exchange in self.capture['exchanges']:
            request = exchange['request']
            route = urlsplit(request['path']).path
            matches = [operations for pattern, operations in paths.items() if re.fullmatch(pattern, route)]
            self.assertEqual(1, len(matches), route)
            self.assertIn(request['method'].lower(), matches[0])
            self.assertNotIn('Authorization', request['headers'])
            self.assertNotIn('/auth/', route)
            text = json.dumps(exchange).lower()
            for secret in ('accesstoken', 'password', 'bearer '):
                self.assertNotIn(secret, text)

    def test_verification_requires_explicit_statuses_in_contract_and_capture(self):
        request_schema = self.contract['components']['schemas']['DiagnosisRequest']
        self.assertTrue({'causeStatus', 'outcomeStatus'} <= set(request_schema['required']))
        attempts = [e for e in self.capture['exchanges']
                    if e['request']['method'] == 'POST' and e['request']['path'].endswith('/diagnosis')]
        missing = next(e for e in attempts if 'causeStatus' not in e['request']['body'])
        self.assertEqual(400, missing['response']['status'])
        self.assertEqual('verification_status_required', missing['response']['body']['code'])
        self.assertTrue(any(e['response']['status'] == 200 and
                            {'causeStatus', 'outcomeStatus'} <= e['request']['body'].keys()
                            for e in attempts))

    def test_negative_cases_replay_and_blank_signature_fields(self):
        exchanges = self.capture['exchanges']
        for status in (404, 409, 412):
            self.assertTrue(any(e['response']['status'] == status for e in exchanges))
        creates = [e for e in exchanges if e['request']['path'] == '/api/v1/tickets']
        self.assertEqual(2, len(creates))
        self.assertEqual(creates[0]['response']['body'], creates[1]['response']['body'])
        self.assertEqual(creates[0]['request']['headers']['Idempotency-Key'], creates[1]['request']['headers']['Idempotency-Key'])
        reports = [e['response']['body'] for e in exchanges if '/technical-report' in e['request']['path'] or e['request']['path'].endswith('/report')]
        self.assertEqual(3, len(reports))
        def check(value):
            if isinstance(value, dict):
                for key, item in value.items():
                    if key.lower() in ('techniciansignature', 'requestersignature', 'approval', 'physicalsignature', 'approvalsignature'):
                        self.assertEqual('', item)
                    check(item)
            elif isinstance(value, list):
                for item in value:
                    check(item)
        for report in reports:
            check(report)


if __name__ == '__main__':
    unittest.main()
