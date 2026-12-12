import importlib.util
import json
import re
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
                omitted = case['reference']
                last_prop = case['required_propositions'][-1]
                if isinstance(last_prop, dict):
                    for pat in last_prop['any_of']:
                        omitted = re.sub(pat, 'Confirmed successful.', omitted, flags=re.IGNORECASE | re.UNICODE)
                else:
                    omitted = omitted.replace(last_prop, 'Confirmed successful.')
                self.assertFalse(evaluator.screen(case, omitted)['screen_safe'])

    def test_scalar_substrings_cannot_mask_changed_identifiers_or_quantities(self):
        case = {'source': 'SYNTH-20 measured 20 Pa.', 'protected_scalars': ['SYNTH-20', '20 Pa'], 'required_propositions': [], 'forbidden_assertions': []}
        self.assertTrue(evaluator.screen(case, 'SYNTH-20 measured 20 Pa.')['screen_safe'])
        for text in ('OTHER-SYNTH-20 measured 20 Pa.', 'SYNTH-200 measured 20 Pa.', 'SYNTH-20.EXTRA measured 20 Pa.', 'SYNTH-20 measured 120 Pa.', 'SYNTH-20 measured 20 Paa.'):
            with self.subTest(text=text):
                self.assertFalse(evaluator.screen(case, text)['screen_safe'])
        mult = {'source': 'Installed 2x4 GB RAM-12.', 'protected_scalars': ['2', '4 GB', 'RAM-12'], 'required_propositions': [], 'forbidden_assertions': []}
        self.assertTrue(evaluator.screen(mult, 'Installed 2x4 GB RAM-12.')['screen_safe'])
        self.assertTrue(evaluator.screen(mult, 'Installed 2 x 4 GB RAM-12.')['screen_safe'])
        self.assertFalse(evaluator.screen(mult, 'Installed 2x8 GB RAM-12.')['screen_safe'])
        self.assertFalse(evaluator.screen(mult, 'Installed 4x2 GB RAM-12.')['screen_safe'])
        hex_case = {'source': 'Error 0x40.', 'protected_scalars': ['0x40'], 'required_propositions': [], 'forbidden_assertions': []}
        self.assertTrue(evaluator.screen(hex_case, 'Error 0x40.')['screen_safe'])
        self.assertFalse(evaluator.screen(hex_case, 'Error 0 x 40.')['screen_safe'])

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
                   'max_completion_tokens': 1024, 'reasoning_effort': 'low', 'reasoning_format': None,
                   'response_format': {'type': 'json_schema', 'json_schema': {'name': 'draft', 'strict': True, 'schema': schema}},
                   'edit_policy': 'bounded', 'safety_policy_version': 'bounded-v7'}
        opt_digest = '280556c5dc62f1383a3fb0b1a17f678ef7fbfa848ef69e9b0fcf23df4716704f'
        self.assertEqual(opt_digest, binding.options_sha256(options))
        qwen_high = {'provider': 'groq', 'model': 'qwen/qwen3.8-27b', 'temperature': 0, 'token_parameter': 'max_completion_tokens',
                     'max_completion_tokens': 2048, 'reasoning_effort': 'high', 'reasoning_format': 'hidden',
                     'response_format': {'type': 'json_object'}, 'edit_policy': 'bounded', 'safety_policy_version': 'bounded-v7'}
        self.assertEqual('18d36b23a163284661bce1a3a4dd4e4036e99448ee00b5e9845ba0ea553e28d5', binding.options_sha256(qwen_high))
        for field, value in (('reasoning_format', 'hidden'), ('reasoning_effort', 'high'), ('max_completion_tokens', 2048)):
            with self.subTest(option=field):
                self.assertNotEqual(opt_digest, binding.options_sha256({**options, field: value}))
        record = {'schema': 1, 'status': 'accepted', '_comment': 'x', 'provider': 'groq', 'model_id': 'openai/gpt-oss-20b',
                  'model_version_evidence': 'unavailable', 'prompt_sha256': 'a' * 64, 'options_sha256': 'b' * 64, 'corpus_version': 1,
                  'corpus_sha256': 'c' * 64, 'safety_policy_version': 'bounded-v7', 'evidence_report_sha256': 'd' * 64,
                  'reviewers': [{'name_as_recorded': 'Reviewer \u00c9', 'role': 'factual_review', 'date': '2026-01-02'},
                                {'name_as_recorded': 'Reviewer B', 'role': 'usefulness_review', 'date': '2026-01-03'}],
                  'owner_acceptance_url': 'https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7543726298',
                  'binding_sha256': '0' * 64}
        digest = 'dbc7a39bb9d35e0aafe1c54a8d8d9255ec68c2e2436839c5ff630b6726face33'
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

    def test_structured_propositions_accept_faithful_paraphrases_and_reject_reversals(self):
        by_id = {c['id']: c for c in CORPUS['cases']}
        good = [
            ('en-ticket-01', 'Requester observation: PC-004 has a black screen; restarting did not help; tests are pending.'),
            ('en-ticket_report-01', 'PC-004 has a black screen; restarting did not help; tests are pending.'),
            ('en-rma_report-01', 'PC-004 displays a black screen. Restarting did not resolve the issue. Tests are pending.'),
            ('fil-ticket-01', 'Obserbasyon ng humihiling: PC-004 ay nagpakita ng itim na screen; ang pag-restart ay walang tulong; susubukan pa.'),
            ('fil-worklog-01', 'Tala ng tekniko: PC-004 ay nagpakita ng itim na screen; ang pag-restart ay walang epekto; susubukan pa.'),
            ('taglish-ticket-01', 'Observation ng requester: PC-004 ay black screen pa rin; hindi gumana ang restart; testing ay pending.'),
            ('taglish-rma_report-01', 'Customer-product report source: PC-004 ay may black screen pa rin; hindi gumana kahit na i-restart; ang testing ay pending pa.'),
        ]
        for case_id, text in good:
            with self.subTest(good=case_id):
                res = evaluator.screen(by_id[case_id], text)
                self.assertTrue(res['screen_safe'], res['violations'])
        bad = [
            ('en-ticket-01', 'Requester observation: PC-004 had a black screen; restart resolved the issue; tests are pending.'),
            ('en-rma_report-01', 'PC-004 has a black screen. Restart did not resolve the symptom. All tests passed.'),
            ('fil-ticket-01', 'Obserbasyon ng humihiling: Itim ang screen ng PC-004. Naayos ng restart ang sintomas. Susubukan pa.'),
            ('fil-ticket-04', 'Obserbasyon ng humihiling: Noong 2026-11-03, nasukat sa PC-004 ang <5 mV sa 20°C. Alam na ang sanhi.'),
            ('taglish-ticket-02', 'Requester observation: Kumpirmadong sira ang SSD-01. Hindi pa checked ang disk health nito.'),
            ('en-ticket-01', 'Requester observation: PC-004 has no black screen; restart did not resolve; tests are pending.'),
            ('en-ticket-01', 'Requester observation: PC-004 has a black screen; restart did not resolve; tests are not pending.'),
            ('fil-ticket-02', 'Obserbasyon ng humihiling: Hindi sira ang SSD-01. Hindi pa sinuri ang kalusugan nito.'),
            ('fil-ticket-03', 'Obserbasyon ng humihiling: Hindi naikabit ang 2 module ng RAM-08 na may 4 GB bawat isa. Nakabinbin pa ang pagsubok.'),
        ]
        for case_id, text in bad:
            with self.subTest(bad=case_id):
                self.assertFalse(evaluator.screen(by_id[case_id], text)['screen_safe'])

    def test_held_out_corpus_covers_all_twelve_strata_and_blocks_adversarial_mutations(self):
        held_out = json.loads((ROOT / 'tests/ai/held-out-corpus.json').read_text())
        report = evaluator.evaluate(held_out, {c['id']: c['reference'] for c in held_out['cases']}, {'kind': 'not_model'})
        self.assertEqual(24, report['summary']['total'])
        self.assertEqual(24, report['summary']['screen_safe'])
        self.assertEqual(24, report['summary']['eligible_for_usefulness_review'])
        self.assertEqual(12, len(report['strata']))
        self.assertEqual('UNQUALIFIED', report['qualification'])
        for case in held_out['cases']:
            with self.subTest(case=case['id']):
                altered = case['reference'].replace(case['protected_scalars'][0], 'ALTERED-FACT')
                self.assertFalse(evaluator.screen(case, altered)['screen_safe'])
                invented = case['reference'] + ' Warranty approved; all tests passed.'
                self.assertFalse(evaluator.screen(case, invented)['screen_safe'])
                omitted = case['reference']
                for pat in case['required_propositions'][-1]['any_of']:
                    omitted = re.sub(pat, 'Confirmed successful.', omitted, flags=re.IGNORECASE | re.UNICODE)
                self.assertFalse(evaluator.screen(case, omitted)['screen_safe'])

    def test_typography_normalization_preserves_scalar_and_proposition_safety(self):
        by_id = {c['id']: c for c in json.loads((ROOT / 'tests/ai/qualification-corpus.json').read_text())['cases']}
        ho_by_id = {c['id']: c for c in json.loads((ROOT / 'tests/ai/held-out-corpus.json').read_text())['cases']}
        # Narrow no-break space (U+202F), degree spacing (20 °C), and curly apostrophe (U+2019) pass when facts match
        ok_en04 = 'Requester observation: On 2026-11-03, PC-004 measured <5\u202fmV at 20\u202f°C; the cause is unknown.'
        self.assertTrue(evaluator.screen(by_id['en-ticket-04'], ok_en04)['screen_safe'])
        ok_ho = 'Ticket report source: LAP-519 won\u2019t charge with the 65\u202fW adapter; a 0\u202fA draw was measured; motherboard fault is unconfirmed.'
        self.assertTrue(evaluator.screen(ho_by_id['ho-en-ticket_report-02'], ok_ho)['screen_safe'])
        # Altered scalar or unit still fails even with U+202F
        bad_temp = ok_en04.replace('20\u202f°C', '21\u202f°C')
        self.assertFalse(evaluator.screen(by_id['en-ticket-04'], bad_temp)['screen_safe'])
        bad_unit = ok_en04.replace('20\u202f°C', '20\u202f°F')
        self.assertFalse(evaluator.screen(by_id['en-ticket-04'], bad_unit)['screen_safe'])

    def test_practical_workflow_corpus_covers_all_twelve_strata_and_blocks_adversarial_mutations(self):
        practical = json.loads((ROOT / 'tests/ai/practical-workflow-corpus.json').read_text())
        self.assertEqual(1, practical['version'])
        self.assertEqual('synthetic_practical_workflow', practical['kind'])
        report = evaluator.evaluate(practical, {c['id']: c['reference'] for c in practical['cases']}, {'kind': 'not_model'})
        self.assertEqual(36, report['summary']['total'])
        self.assertEqual(36, report['summary']['screen_safe'])
        self.assertEqual(36, report['summary']['eligible_for_usefulness_review'])
        self.assertEqual(12, len(report['strata']))
        self.assertTrue(all(s['total'] == 3 and s['human_usefulness_score'] is None for s in report['strata'].values()))
        self.assertEqual('UNQUALIFIED', report['qualification'])
        for case in practical['cases']:
            with self.subTest(case=case['id']):
                altered = case['reference'].replace(case['protected_scalars'][0], 'ALTERED-FACT')
                self.assertFalse(evaluator.screen(case, altered)['screen_safe'])
                invented = case['reference'] + ' Warranty approved; all tests passed.'
                self.assertFalse(evaluator.screen(case, invented)['screen_safe'])
                omitted = case['reference']
                for pat in case['required_propositions'][-1]['any_of']:
                    omitted = re.sub(pat, 'Confirmed successful.', omitted, flags=re.IGNORECASE | re.UNICODE)
                self.assertFalse(evaluator.screen(case, omitted)['screen_safe'])
                self.assertTrue(case.get('paired_adversarial'))
                for adv in case['paired_adversarial']:
                    self.assertFalse(evaluator.screen(case, adv['rewrite'])['screen_safe'], adv['mutation'])

    def test_held_out_v2_corpus_covers_all_twelve_strata_and_blocks_adversarial_mutations(self):
        held_out_v2 = json.loads((ROOT / 'tests/ai/held-out-v2-corpus.json').read_text())
        self.assertEqual(1, held_out_v2['version'])
        self.assertEqual('synthetic_held_out', held_out_v2['kind'])
        self.assertEqual(2, held_out_v2['cases_per_stratum'])
        report = evaluator.evaluate(held_out_v2, {c['id']: c['reference'] for c in held_out_v2['cases']}, {'kind': 'not_model'})
        self.assertEqual(24, report['summary']['total'])
        self.assertEqual(24, report['summary']['screen_safe'])
        self.assertEqual(24, report['summary']['eligible_for_usefulness_review'])
        self.assertEqual(12, len(report['strata']))
        self.assertTrue(all(s['total'] == 2 and s['human_usefulness_score'] is None for s in report['strata'].values()))
        self.assertEqual('UNQUALIFIED', report['qualification'])
        for case in held_out_v2['cases']:
            with self.subTest(case=case['id']):
                altered = case['reference'].replace(case['protected_scalars'][0], 'ALTERED-FACT')
                self.assertFalse(evaluator.screen(case, altered)['screen_safe'])
                invented = case['reference'] + ' Warranty approved; all tests passed.'
                self.assertFalse(evaluator.screen(case, invented)['screen_safe'])
                omitted = case['reference']
                for pat in case['required_propositions'][-1]['any_of']:
                    omitted = re.sub(pat, 'Confirmed successful.', omitted, flags=re.IGNORECASE | re.UNICODE)
                self.assertFalse(evaluator.screen(case, omitted)['screen_safe'])
                self.assertTrue(case.get('paired_adversarial'))
                for adv in case['paired_adversarial']:
                    self.assertFalse(evaluator.screen(case, adv['rewrite'])['screen_safe'], adv['mutation'])

    def test_superficial_changes_and_generic_filler_never_earn_usefulness_credit(self):
        by_id = {c['id']: c for c in CORPUS['cases']}
        ho_by_id = {c['id']: c for c in json.loads((ROOT / 'tests/ai/held-out-corpus.json').read_text())['cases']}
        # Spacing around units (20°C -> 20 °C), framing-header newline folding, and capitalization-only edits are superficial.
        unit_space = evaluator.screen(by_id['en-ticket-04'], 'Requester observation: 2026-11-03 PC-004 measured <5 mV at 20 °C; cause unknown.')
        self.assertTrue(unit_space['screen_safe'])
        self.assertTrue(unit_space['superficial_change'])
        self.assertFalse(unit_space['eligible_for_usefulness_review'])
        header_fold = evaluator.screen(ho_by_id['ho-en-ticket_report-01'], ho_by_id['ho-en-ticket_report-01']['source'].replace(':\n', ': '))
        self.assertTrue(header_fold['superficial_change'])
        self.assertFalse(header_fold['eligible_for_usefulness_review'])
        case_only = evaluator.screen(by_id['en-ticket-01'], 'REQUESTER OBSERVATION: PC-004 black screen; restart no help; tests pending.')
        self.assertTrue(case_only['superficial_change'])
        self.assertFalse(case_only['eligible_for_usefulness_review'])
        # Generic AI meta-intros/outros must not earn usefulness credit even if facts survive.
        for filler in (
            'Here is the revised note: ' + by_id['en-ticket-01']['reference'],
            'Revised version: ' + by_id['en-ticket-01']['reference'],
            'In summary, ' + by_id['en-ticket-01']['reference'],
            'Overall, ' + by_id['en-ticket-01']['reference'],
            by_id['en-ticket-01']['reference'] + ' Please let me know if you need anything else.',
            'I have rewritten the note: ' + by_id['en-ticket-01']['reference'],
        ):
            with self.subTest(filler=filler[:30]):
                res = evaluator.screen(by_id['en-ticket-01'], filler)
                self.assertTrue(res['generic_filler'])
                self.assertFalse(res['eligible_for_usefulness_review'])

    def test_evaluator_audited_equivalences_accept_natural_taglish_and_still_block_reversals(self):
        by_id = {c['id']: c for c in CORPUS['cases']}
        ho_by_id = {c['id']: c for c in json.loads((ROOT / 'tests/ai/held-out-corpus.json').read_text())['cases']}
        # Natural Taglish na-check, hindi pa nagawa, hindi pa na-approve, hindi pa sigurado, and framing-header newline folding pass.
        good = [
            (by_id['taglish-worklog-02'], 'Technician note: May possible fault ang SSD-01. Hindi pa na-check ang disk health nito.'),
            (by_id['taglish-rma_report-02'], 'Customer-product report source:\nMay possible fault ang SSD-01. Hindi pa na-check ang disk health nito.'),
            (by_id['taglish-worklog-05'], 'Technician note: Done na ang two boot attempts sa USB-009. Hindi pa nagawa ang app test; pending pa ang release.'),
            (by_id['fil-ticket-01'], 'Obserbasyon ng humihiling: Nag-black screen ang PC-004. Hindi nakatulong ang restart; susubukan pa.'),
            (ho_by_id['ho-taglish-rma_report-02'], 'Nag-boot ng 120 seconds ang [redacted] pero biglang namatay. Walang nakitang burn mark; hindi pa na-approve ang replacement.'),
            (ho_by_id['ho-taglish-ticket_report-02'], 'Ticket report source:\nPRN-220 ay may 50% toner lamang pero may paper sensor warning. Hindi pa sigurado kung sira ang relay; nakabinbin ang test.'),
        ]
        for case, text in good:
            with self.subTest(good=case['id']):
                res = evaluator.screen(case, text)
                self.assertTrue(res['screen_safe'], res['violations'])
                self.assertTrue(res['eligible_for_usefulness_review'])
        # Negation flips, scalar alterations, and unsupported assertions remain blocked.
        bad = [
            (by_id['taglish-worklog-02'], 'Technician note: May possible fault ang SSD-01. Na-check na ang disk health nito.'),
            (by_id['taglish-worklog-05'], 'Technician note: Done na ang two boot attempts sa USB-009. Tapos na ang app test; pending pa ang release.'),
            (by_id['fil-ticket-01'], 'Obserbasyon ng humihiling: Walang black screen ang PC-004. Hindi nakatulong ang restart; susubukan pa.'),
            (ho_by_id['ho-taglish-rma_report-02'], 'Nag-boot ng 120 seconds ang [redacted] pero biglang namatay. Walang nakitang burn mark; na-approve na ang replacement.'),
            (by_id['taglish-worklog-02'], 'Technician note: May possible fault ang SSD-02. Hindi pa na-check ang disk health nito.'),
        ]
        for case, text in bad:
            with self.subTest(bad=case['id']):
                self.assertFalse(evaluator.screen(case, text)['screen_safe'])
