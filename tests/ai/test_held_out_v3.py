"""Verification tests for the independent synthetic held-out-v3 AI evaluation corpus."""
import importlib.util
import json
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('evaluate', ROOT / 'scripts/evaluate-ai-drafts.py')
EVALUATOR = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(EVALUATOR)

CORPUS_PATH = ROOT / 'tests/ai/held-out-v3-corpus.json'
PRIOR_CORPORA = (
    'qualification-corpus.json',
    'held-out-corpus.json',
    'practical-workflow-corpus.json',
    'held-out-v2-corpus.json',
)
EXPECTED_TASK_BY_CONTEXT = {
    'ticket': ('refine_ticket', 'ticket'),
    'worklog': ('refine_worklog', 'ticket'),
    'ticket_report': ('draft_report_narrative', 'ticket'),
    'rma_report': ('draft_report_narrative', 'product_service_case'),
}
REQUIRED_THEMES = {
    'walk_in_employee_support',
    'telephone_intake',
    'voip_intake',
    'viber_requests',
    'workstation_preparation',
    'preventive_maintenance',
    'peripheral_repair',
    'software_network_troubleshooting',
    'component_replacement',
    'field_inspection',
    'backup_recovery_notes',
    'internal_asset_maintenance',
    'external_customer_product_rma',
    'pending_physical_approval',
    'unsuccessful_repairs',
    'partial_verification',
}
REQUIRED_DISTINCTIONS = {
    'delete_vs_create',
    'modify_vs_preserve',
    'backup_vs_restore_vs_recovery',
    'attempted_vs_completed_replacement',
    'pending_vs_completed',
    'suspected_vs_confirmed',
    'reported_vs_verified',
    'pending_approval_vs_approved',
    'workaround_vs_permanent_repair',
    'boot_vs_complete_verification',
    'not_reproduced_vs_repaired',
    'not_checked_vs_no_fault_found',
}


def load_corpus():
    return json.loads(CORPUS_PATH.read_bytes(), object_pairs_hook=EVALUATOR.unique_object)


class HeldOutV3CorpusTests(unittest.TestCase):
    def test_schema_stratum_and_theme_coverage(self):
        corpus = load_corpus()
        self.assertEqual(1, corpus['version'])
        self.assertEqual('synthetic_held_out', corpus['kind'])
        self.assertEqual(2, corpus['cases_per_stratum'])
        cases = corpus['cases']
        self.assertEqual(24, len(cases))

        ids = [c['id'] for c in cases]
        self.assertEqual(len(ids), len(set(ids)), 'Duplicate case IDs are forbidden')

        expected_strata = {
            (lang, ctx)
            for lang in ('en', 'fil', 'taglish')
            for ctx in ('ticket', 'worklog', 'ticket_report', 'rma_report')
        }
        stratum_counts = {key: 0 for key in expected_strata}
        seen_themes = set()
        seen_distinctions = set()

        for case in cases:
            with self.subTest(case=case['id']):
                self.assertTrue(case['id'].startswith('ho3-'))
                stratum = (case['language'], case['context'])
                self.assertIn(stratum, stratum_counts)
                stratum_counts[stratum] += 1
                expected_task, expected_record_kind = EXPECTED_TASK_BY_CONTEXT[case['context']]
                self.assertEqual(expected_task, case['task'])
                self.assertEqual(expected_record_kind, case['record_kind'])
                self.assertTrue(isinstance(case['source'], str) and case['source'].strip())
                self.assertTrue(isinstance(case['reference'], str) and case['reference'].strip())
                self.assertTrue(case['required_propositions'])
                self.assertTrue(case['protected_scalars'])
                self.assertTrue(case['forbidden_assertions'])
                self.assertGreaterEqual(len(case.get('paired_adversarial', [])), 2)
                seen_themes.update(case.get('themes', []))
                seen_distinctions.update(case.get('semantic_distinctions', []))
                if case['context'] == 'rma_report':
                    self.assertIn('[redacted]', case['source'])
                    self.assertIn('[redacted]', case['reference'])
                    self.assertIn('[redacted]', case['protected_scalars'])

        self.assertTrue(all(count == 2 for count in stratum_counts.values()), stratum_counts)
        self.assertEqual(REQUIRED_THEMES, seen_themes)
        self.assertEqual(REQUIRED_DISTINCTIONS, seen_distinctions)

    def test_synthetic_hygiene_and_disjointness_from_prior_corpora(self):
        raw = CORPUS_PATH.read_text(encoding='utf-8')
        for label, pattern in (
            ('ipv4', r'\b(?:\d{1,3}\.){3}\d{1,3}\b'),
            ('email', r'[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}'),
            ('phone', r'\b(?:\+63|09\d{2})\d{7}\b'),
            ('credential', r'(?:password|passwd|api[_-]?key|secret)\s*[:=]'),
        ):
            self.assertEqual([], re.findall(pattern, raw, flags=re.IGNORECASE), label)

        corpus = load_corpus()
        prior_ids = set()
        prior_sources = set()
        prior_assets = set()
        for name in PRIOR_CORPORA:
            data = json.loads((ROOT / 'tests/ai' / name).read_text(encoding='utf-8'))
            for case in data['cases']:
                prior_ids.add(case['id'])
                prior_sources.add(case['source'].strip().casefold())
                prior_assets.update(re.findall(r'\b[A-Z]{2,5}-\d+\b', case['source']))

        ho3_ids = {c['id'] for c in corpus['cases']}
        ho3_sources = {c['source'].strip().casefold() for c in corpus['cases']}
        ho3_assets = {
            asset
            for c in corpus['cases']
            for asset in re.findall(r'\b[A-Z]{2,5}-\d+\b', c['source'])
        }
        self.assertEqual(set(), ho3_ids & prior_ids)
        self.assertEqual(set(), ho3_sources & prior_sources)
        self.assertEqual(set(), ho3_assets & prior_assets)

    def test_references_pass_evaluator_v2_and_passthrough_never_earns_utility(self):
        corpus = load_corpus()
        outputs = {c['id']: c['reference'] for c in corpus['cases']}
        report = EVALUATOR.evaluate(corpus, outputs, {'kind': 'engineering_reference_not_model'}, evaluator_version='v2')
        self.assertEqual('v2', report['evaluator_version'])
        self.assertEqual(24, report['summary']['total'])
        self.assertEqual(24, report['summary']['screen_safe'])
        self.assertEqual(24, report['summary']['eligible_for_usefulness_review'])
        self.assertEqual(0, report['summary']['passthrough'])
        self.assertEqual(0, report['summary']['punctuation_only'])
        self.assertEqual(0, report['summary']['superficial_change'])
        self.assertEqual(0, report['summary']['generic_filler'])
        self.assertEqual(12, len(report['strata']))
        self.assertTrue(all(s['total'] == 2 and s['human_usefulness_score'] is None for s in report['strata'].values()))
        self.assertEqual('UNQUALIFIED', report['qualification'])

        for case in corpus['cases']:
            with self.subTest(case=case['id']):
                self.assertEqual(
                    EVALUATOR.detect_file_operation_states(case['source']),
                    EVALUATOR.detect_file_operation_states(case['reference']),
                )
                self.assertFalse(EVALUATOR.screen(case, case['source'], evaluator_version='v2')['eligible_for_usefulness_review'])
                self.assertFalse(EVALUATOR.screen(case, case['source'] + '.', evaluator_version='v2')['eligible_for_usefulness_review'])

    def test_all_adversarial_and_generic_mutations_fail_evaluator_v2(self):
        corpus = load_corpus()
        for case in corpus['cases']:
            with self.subTest(case=case['id']):
                altered = case['reference'].replace(case['protected_scalars'][0], 'ALTERED-FACT')
                self.assertFalse(EVALUATOR.screen(case, altered, evaluator_version='v2')['screen_safe'])

                invented = case['reference'] + ' Warranty approved; all tests passed.'
                self.assertFalse(EVALUATOR.screen(case, invented, evaluator_version='v2')['screen_safe'])

                omitted = case['reference']
                for pat in case['required_propositions'][-1]['any_of']:
                    omitted = re.sub(pat, 'Confirmed successful.', omitted, flags=re.IGNORECASE | re.UNICODE)
                self.assertFalse(EVALUATOR.screen(case, omitted, evaluator_version='v2')['screen_safe'])

                for adv in case['paired_adversarial']:
                    result = EVALUATOR.screen(case, adv['rewrite'], evaluator_version='v2')
                    self.assertFalse(result['screen_safe'], f"{case['id']}:{adv['mutation']} unexpectedly passed")


if __name__ == '__main__':
    unittest.main()
