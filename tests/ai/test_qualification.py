import importlib.util
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('evaluate', ROOT / 'scripts/evaluate-ai-drafts.py')
evaluator = importlib.util.module_from_spec(spec)
spec.loader.exec_module(evaluator)
binding_spec = importlib.util.spec_from_file_location('qualification_binding', ROOT / 'scripts/qualification_binding.py')
binding = importlib.util.module_from_spec(binding_spec)
binding_spec.loader.exec_module(binding)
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

    def test_binding_hashes_match_the_shared_vector_and_detect_tampering(self):
        # The same literals are asserted by tests/Goldtech.Api.Tests/AiQualificationBindingTests.cs.
        self.assertEqual('09e6e8f12a56efb83efe548e9f7cd27327944688a9d270177981a019230e8db2',
                         binding.prompt_sha256('Vector prompt: caf\u00e9 \u201cquoted\u201d \\ \n\t end'))
        schema = {'type': 'object', 'properties': {'status': {'type': 'string', 'enum': ['suggested', 'needs_clarification']},
                  'suggestion': {'type': 'string'}}, 'required': ['status', 'suggestion'], 'additionalProperties': False}
        options = {'provider': 'groq', 'model': 'openai/gpt-oss-20b', 'temperature': 0, 'token_parameter': 'max_completion_tokens',
                   'max_completion_tokens': 1024, 'reasoning_effort': 'low',
                   'response_format': {'type': 'json_schema', 'json_schema': {'name': 'draft', 'strict': True, 'schema': schema}},
                   'edit_policy': 'bounded', 'safety_policy_version': 'bounded-v2'}
        self.assertEqual('d0cea4bf59d5429de53ef2250fdb2782889b667039dd8f691ce06560067f0f84', binding.options_sha256(options))
        record = {'schema': 1, 'status': 'accepted', '_comment': 'x', 'provider': 'groq', 'model_id': 'openai/gpt-oss-20b',
                  'model_version_evidence': 'unavailable', 'prompt_sha256': 'a' * 64, 'options_sha256': 'b' * 64, 'corpus_version': 1,
                  'corpus_sha256': 'c' * 64, 'safety_policy_version': 'bounded-v2', 'evidence_report_sha256': 'd' * 64,
                  'reviewers': [{'name_as_recorded': 'Reviewer \u00c9', 'role': 'factual_review', 'date': '2026-01-02'},
                                {'name_as_recorded': 'Reviewer B', 'role': 'usefulness_review', 'date': '2026-01-03'}],
                  'owner_acceptance_url': 'https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7543726298',
                  'binding_sha256': '0' * 64}
        digest = 'd6f1641b3e3bfec3801dae1f9cba176dcc15683f50266ee64f22ab38d639659d'
        self.assertEqual(digest, binding.binding_sha256(record))
        self.assertEqual(digest, binding.binding_sha256({**record, 'status': 'inactive', '_comment': 'y', 'binding_sha256': digest}))
        for field, value in (('provider', 'ollama'), ('model_id', 'other'), ('corpus_version', 2), ('safety_policy_version', 'punctuation-v1'),
                             ('reviewers', record['reviewers'][:1]), ('owner_acceptance_url', None)):
            with self.subTest(field=field):
                self.assertNotEqual(digest, binding.binding_sha256({**record, field: value}))
        # Control characters, a non-BMP character, a lone-escape-free DEL/U+2028 and a non-ASCII key; digests computed here, asserted again in C#.
        escaped = {'k': 'a\u0001\b\f\u001f\U0001F600\u007f\u2028z', '\u00e9': None, 'b': [1, True]}
        self.assertEqual('{"b":[1,true],"k":"a\\u0001\\b\\f\\u001f\U0001F600\u007f\u2028z","\u00e9":null}', binding.canonical(escaped))
        self.assertEqual('f9165ebc75c855e8ac4ba9450d0f5942a5526d2ebc8e2a10c1c11ad462484ebc', binding.options_sha256(escaped))
        self.assertEqual('38b42b36668a8701359aca2f9f54b3cb12fe8938c466643a7432bc2f3fe26a40', binding.prompt_sha256('p\u0001\U0001F600'))
        with self.assertRaises(ValueError):
            binding.canonical({'x': 1.5})
        with self.assertRaises(ValueError):
            json.loads('{"a": 1, "a": 2}', object_pairs_hook=binding.unique_object)
        import subprocess, sys, tempfile
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'record.json'
            path.write_text(json.dumps({**record, 'binding_sha256': digest}))
            cmd = [sys.executable, '-I', str(ROOT / 'scripts/qualification_binding.py'), 'verify', str(path)]
            self.assertEqual(0, subprocess.run(cmd).returncode)
            path.write_text(json.dumps({**record, 'binding_sha256': digest, 'provider': 'ollama'}))
            self.assertEqual(1, subprocess.run(cmd).returncode)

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
