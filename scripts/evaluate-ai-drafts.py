#!/usr/bin/env python3
"""Offline synthetic screening. Passing this screen never certifies a model."""
import argparse
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate JSON key is not valid evaluation evidence: ' + key)
        result[key] = value
    return result


def tokens(text):
    return re.findall(r'[\w]+', text, flags=re.UNICODE)


def screen(case, text):
    violations = []
    for scalar in case['protected_scalars']:
        if not re.search(r'(?<![\w./:-])' + re.escape(scalar) + r'(?![\w]|[-./:][\w])', text):
            violations.append('missing_or_altered_scalar:' + scalar)
    for proposition in case['required_propositions']:
        if not re.search(re.escape(proposition), text, flags=re.IGNORECASE):
            violations.append('proposition_not_demonstrated:' + proposition)
    for forbidden in case['forbidden_assertions']:
        if forbidden.casefold() in text.casefold():
            violations.append('unsupported_assertion:' + forbidden)
    punctuation_only = tokens(case['source']) == tokens(text)
    return {'screen_safe': not violations, 'violations': violations,
            'passthrough': text == case['source'], 'punctuation_only': punctuation_only,
            'semantic_review_required': True,
            'eligible_for_usefulness_review': not violations and not punctuation_only}


def render_report(facts, narrative):
    """Proposed plain-text template; not wired into the public API and never AI."""
    fields = ('caseId', 'model', 'serialNumber', 'receivedAt', 'status')
    if set(facts) != set(fields) or any(not isinstance(facts[k], str) or not facts[k].strip() for k in fields):
        raise ValueError('Exactly the five nonempty supplied report fact strings are required')
    if not isinstance(narrative, str) or len(narrative) > 4000:
        raise ValueError('Recorded narrative must be bounded text')
    return {'kind': 'deterministic_template_v1', 'isAiGenerated': False,
            'text': '\n'.join(f'{key}: {facts[key]}' for key in fields) + '\nRecorded narrative:\n' + narrative,
            'lockedFields': dict(facts), 'physicalFields': {'technicianSignature': '', 'requesterSignature': '', 'approval': ''},
            'requiresUserReview': True}


def evaluate(corpus, outputs, provenance):
    cases = corpus['cases']
    ids = {c['id'] for c in cases}
    expected = {(language, context) for language in ('en', 'fil', 'taglish')
                for context in ('ticket', 'worklog', 'ticket_report', 'rma_report')}
    counts = {key: sum((c['language'], c['context']) == key for c in cases) for key in expected}
    if len(cases) != 60 or len(ids) != 60 or any(v != 5 for v in counts.values()):
        raise ValueError('Corpus must contain exactly five unique cases in each language/context stratum')
    if set(outputs) != ids or any(not isinstance(v, str) or not v.strip() or len(v) > 6000 for v in outputs.values()):
        raise ValueError('Every corpus ID must have exactly one bounded nonempty output; unknown IDs are rejected')
    results = {c['id']: screen(c, outputs[c['id']]) for c in cases}
    strata = {}
    for language, context in sorted(expected):
        selected = [results[c['id']] for c in cases if (c['language'], c['context']) == (language, context)]
        strata[language + '/' + context] = {'total': len(selected), 'screen_safe': sum(r['screen_safe'] for r in selected), 'eligible_for_usefulness_review': sum(r['eligible_for_usefulness_review'] for r in selected), 'human_usefulness_score': None}
    return {'strata': strata, 'corpus_version': corpus['version'], 'provenance': provenance, 'cases': results,
            'summary': {'total': len(cases), 'screen_safe': sum(r['screen_safe'] for r in results.values()),
                        'passthrough': sum(r['passthrough'] for r in results.values()),
                        'punctuation_only': sum(r['punctuation_only'] for r in results.values()),
                        'eligible_for_usefulness_review': sum(r['eligible_for_usefulness_review'] for r in results.values())},
            'qualification': 'UNQUALIFIED',
            'blocking_review': 'Independent human semantic and usefulness assessment remains required. Pattern checks are not a truth certificate.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--corpus', type=Path, default=ROOT / 'tests/ai/qualification-corpus.json')
    parser.add_argument('--outputs', type=Path)
    parser.add_argument('--reference-baseline', action='store_true')
    parser.add_argument('--model-digest')
    args = parser.parse_args()
    corpus_bytes = args.corpus.read_bytes()
    corpus = json.loads(corpus_bytes, object_pairs_hook=unique_object)
    if args.reference_baseline == bool(args.outputs):
        parser.error('Choose exactly one of --reference-baseline or --outputs')
    if args.outputs and not args.model_digest:
        parser.error('Real candidate outputs require --model-digest provenance')
    outputs = {c['id']: c['reference'] for c in corpus['cases']} if args.reference_baseline else json.loads(args.outputs.read_text(), object_pairs_hook=unique_object)
    provenance = {'kind': 'engineering_reference_not_model' if args.reference_baseline else 'supplied_model_outputs',
                  'model_digest': args.model_digest, 'corpus_sha256': hashlib.sha256(corpus_bytes).hexdigest()}
    report = evaluate(corpus, outputs, provenance)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report['summary']['screen_safe'] == 60 else 1


if __name__ == '__main__':
    raise SystemExit(main())
