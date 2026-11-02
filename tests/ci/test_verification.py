import importlib.util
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
