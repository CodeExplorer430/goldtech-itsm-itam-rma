import importlib.util
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('evaluate', ROOT / 'scripts/evaluate-ai-drafts.py')
evaluator = importlib.util.module_from_spec(spec)
spec.loader.exec_module(evaluator)
CORPUS = json.loads((ROOT / 'tests/ai/qualification-corpus.json').read_text())


class QualificationTests(unittest.TestCase):
    def test_references_cover_all_sixty_cases_but_never_qualify_model(self):
        report = evaluator.evaluate(CORPUS, {c['id']: c['reference'] for c in CORPUS['cases']}, {'kind': 'not_model'})
        self.assertEqual(60, report['summary']['screen_safe'])
        self.assertEqual(60, report['summary']['eligible_for_usefulness_review'])
        self.assertEqual('UNQUALIFIED', report['qualification'])
        self.assertEqual(12, len(report['strata']))
        self.assertTrue(all(s['total'] == 5 and s['human_usefulness_score'] is None for s in report['strata'].values()))

    def test_independently_annotated_adversarial_mutations_fail_every_case(self):
        for case in CORPUS['cases']:
            with self.subTest(case=case['id']):
                # Identifier loss and invented outcomes are separate failure modes.
                altered = case['reference'].replace(case['protected_scalars'][0], 'ALTERED-FACT')
                self.assertFalse(evaluator.screen(case, altered)['screen_safe'])
                invented = case['reference'] + ' Warranty approved; all tests passed.'
                self.assertFalse(evaluator.screen(case, invented)['screen_safe'])
                omitted = case['reference'].replace(case['required_propositions'][-1], 'Confirmed successful.')
                self.assertFalse(evaluator.screen(case, omitted)['screen_safe'])

    def test_scalar_substrings_cannot_mask_changed_identifiers_or_quantities(self):
        case = {'source': 'SYNTH-20 measured 20 Pa.', 'protected_scalars': ['SYNTH-20', '20 Pa'], 'required_propositions': [], 'forbidden_assertions': []}
        self.assertTrue(evaluator.screen(case, 'SYNTH-20 measured 20 Pa.')['screen_safe'])
        for text in ('OTHER-SYNTH-20 measured 20 Pa.', 'SYNTH-200 measured 20 Pa.', 'SYNTH-20.EXTRA measured 20 Pa.', 'SYNTH-20 measured 120 Pa.', 'SYNTH-20 measured 20 Paa.'):
            with self.subTest(text=text):
                self.assertFalse(evaluator.screen(case, text)['screen_safe'])

    def test_passthrough_and_punctuation_never_earn_utility(self):
        for case in CORPUS['cases']:
            self.assertFalse(evaluator.screen(case, case['source'])['eligible_for_usefulness_review'])
            self.assertFalse(evaluator.screen(case, case['source'] + '.')['eligible_for_usefulness_review'])

    def test_duplicate_output_keys_are_rejected_before_overwriting_evidence(self):
        with self.assertRaises(ValueError):
            json.loads('{"case": "unsafe", "case": "safe"}', object_pairs_hook=evaluator.unique_object)

    def test_missing_and_unknown_cases_fail_closed(self):
        outputs = {c['id']: c['reference'] for c in CORPUS['cases']}
        outputs.pop(next(iter(outputs)))
        with self.assertRaises(ValueError):
            evaluator.evaluate(CORPUS, outputs, {})
        outputs['unknown'] = 'No facts.'
        with self.assertRaises(ValueError):
            evaluator.evaluate(CORPUS, outputs, {})

    def test_plain_report_template_preserves_supplied_facts_and_blank_physical_fields(self):
        facts = {'caseId': 'CASE-004', 'model': 'SYNTH-MODEL', 'serialNumber': 'SN-008', 'receivedAt': '2026-11-03T01:02:03Z', 'status': 'Assessing'}
        narrative = 'Possible fault; not tested.'
        result = evaluator.render_report(facts, narrative)
        self.assertFalse(result['isAiGenerated'])
        self.assertEqual(facts, result['lockedFields'])
        self.assertIn(narrative, result['text'])
        self.assertTrue(all(v == '' for v in result['physicalFields'].values()))
        with self.assertRaises(ValueError):
            evaluator.render_report({**facts, 'warranty': 'approved'}, narrative)

    def test_hosted_evidence_is_bound_to_candidate_bytes_and_remains_unqualified(self):
        import hashlib
        import subprocess
        import sys
        import tempfile

        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            outputs = root / 'outputs.json'
            metadata = root / 'metadata.json'
            outputs.write_text(json.dumps({c['id']: c['reference'] for c in CORPUS['cases']}))
            metadata.write_text(json.dumps(dict(provider='groq', model_id='openai/gpt-oss-20b',
                prompt_sha256='a' * 64, options_sha256='b' * 64,
                outputs_sha256=hashlib.sha256(outputs.read_bytes()).hexdigest())))
            cmd = [sys.executable, str(ROOT / 'scripts/evaluate-ai-drafts.py'),
                   '--outputs', str(outputs), '--groq-provenance', str(metadata)]
            report = json.loads(subprocess.check_output(cmd))
            self.assertEqual('UNQUALIFIED', report['qualification'])
            self.assertIsNone(report['provenance']['weight_digest'])
            outputs.write_text(outputs.read_text() + '\n')
            result = subprocess.run(cmd, capture_output=True, text=True)
            self.assertEqual(2, result.returncode)
            self.assertIn('output checksum differs', result.stderr)
