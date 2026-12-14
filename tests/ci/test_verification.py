import importlib.util
import os
import subprocess
import sys
import tempfile
from pathlib import Path
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

SCRIPTS = Path(__file__).resolve().parents[2] / 'scripts'
def module(name):
    spec = importlib.util.spec_from_file_location(name, SCRIPTS / (name + '.py'))
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result

class EvidenceTests(unittest.TestCase):
    def test_reviewed_inventories_reject_deleted_or_substituted_cases(self):
        checker = module('verify-web-mobile')
        import json
        baseline = json.loads((SCRIPTS.parent / 'infra/ci/test-inventory.json').read_text())
        for kind in ('web', 'mobile'):
            names = baseline[kind]
            checker.enforce_count(kind, len(names), names)
            for wrong in (names[:-1], ['unexpected scenario'] + names[1:]):
                with self.assertRaises(RuntimeError): checker.enforce_count(kind, len(wrong), wrong)
        self.assertEqual(len(baseline['desktop-unit-sha256']), 1072)
        self.assertEqual(len(set(baseline['desktop-unit-sha256'])), 1072)
        self.assertEqual(baseline['desktop-unit-count'], 1072)

    def test_hashed_scenarios_reject_collisions_and_same_count_substitution(self):
        import hashlib
        checker = module('check-trx')
        def evidence(names):
            count = len(names)
            return '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary outcome="Completed"><Counters total="%d" executed="%d" passed="%d" failed="0" notExecuted="0" /></ResultSummary><Results>' % (count, count, count) + ''.join('<UnitTestResult testName="' + name + '" outcome="Passed" />' for name in names) + '</Results></TestRun>'
        digest = hashlib.sha256(b'full scenario identity').hexdigest()
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'evidence.trx'
            path.write_text(evidence(['full scenario identity']))
            self.assertEqual(checker.verify(path, inventory_sha256=[digest]), 1)
            with self.assertRaises(ValueError): checker.verify(path, inventory_sha256=['0' * 64])
            with self.assertRaises(ValueError): checker.verify(path, inventory_sha256=[digest, digest])
            path.write_text(evidence(['full scenario identity', 'full scenario identity']))
            with self.assertRaises(ValueError): checker.verify(path, inventory_sha256=[digest])

    def test_database_target_rejects_ambiguous_or_nonlocal_connections(self):
        validate = module('ci_safety').validate_test_database
        validate('Host=localhost;Database=isolated_test;Username=synthetic;Password=synthetic')
        for connection in ['Database=production;Password=synthetic_test',
                           'Host=localhost;Database=foo_test_backup',
                           'Host=remote;Database=foo_test',
                           'Host=localhost;Database=foo_test;Database=production',
                           'Host=localhost;Database="foo_test"']:
            with self.subTest(connection=connection), self.assertRaises(ValueError):
                validate(connection)
        # Exercise the real JS entry point: invalid targets must stop before either
        # provisioning or TLS/process startup and must never echo credentials.
        with tempfile.TemporaryDirectory(prefix='goldtech-preflight-test-') as scratch:
            marker = Path(scratch) / 'mutation'
            for command in ('dotnet', 'openssl'):
                stub = Path(scratch) / command
                stub.write_text('#!/bin/sh\nprintf attempted >> "$MUTATION_MARKER"\nexit 99\n')
                stub.chmod(0o700)
            control = subprocess.run([str(Path(scratch) / 'openssl')],
                                     env={**os.environ, 'MUTATION_MARKER': str(marker)})
            self.assertEqual(control.returncode, 99)
            self.assertTrue(marker.exists())
            marker.unlink()
            for target in ('Host=localhost;Database=isolated_test;Database=production',
                           'Host=remote.invalid;Database=isolated_test'):
                secret = 'DoNotEchoSyntheticCredential'
                environment = {**os.environ, 'PATH': scratch + os.pathsep + os.environ['PATH'],
                               'MUTATION_MARKER': str(marker),
                               'ConnectionStrings__Database': target + ';Password=' + secret}
                for command in ([sys.executable, str(SCRIPTS / 'ci_safety.py')],
                                ['node', str(SCRIPTS / 'smoke-same-origin.mjs')]):
                    result = subprocess.run(command, env=environment, capture_output=True, text=True)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn('preflight', result.stderr)
                    self.assertNotIn(secret, result.stdout + result.stderr)
                    self.assertNotIn(target, result.stdout + result.stderr)
                self.assertFalse(marker.exists(), 'Invalid target reached a mutation command')

    def test_trx_rejects_missing_empty_failure_skip_and_wrong_count(self):
        checker = module('check-trx')
        ns = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
        for total, executed, passed, failed, skipped in [(0,0,0,0,0),(1,1,0,1,0),(1,0,0,0,1),(1,1,1,0,0)]:
            xml = f'<TestRun xmlns="{ns}"><ResultSummary outcome="Completed"><Counters total="{total}" executed="{executed}" passed="{passed}" failed="{failed}" notExecuted="{skipped}"/></ResultSummary><Results><UnitTestResult outcome="Passed"/></Results></TestRun>'
            with patch.object(checker.ET, 'parse', return_value=ET.ElementTree(ET.fromstring(xml))), self.assertRaises(ValueError):
                checker.verify(None, expected=9)
        with patch.object(checker.ET, 'parse', side_effect=FileNotFoundError()), self.assertRaises(FileNotFoundError):
            checker.verify(None)

    def test_web_and_mobile_reject_empty_failed_skipped_evidence(self):
        checker = module('verify-web-mobile')
        for report in [{}, {'success': True,'numTotalTests':0}, {'success':False,'numTotalTests':1}, {'success':True,'numTotalTests':1,'numFailedTests':0,'numPendingTests':1}]:
            with self.assertRaises(RuntimeError): checker.validate_web_report(report)
        for report in ['', '{"type":"done","success":true}', '{"type":"done","success":false}']:
            with self.assertRaises(RuntimeError): checker.validate_mobile_report(report)

if __name__ == '__main__': unittest.main()
