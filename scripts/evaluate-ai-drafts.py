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


_FRAMING_HEADER_RE = re.compile(
    r'^(?:Ticket report source|Customer-product report source|Pinagmulan ng ticket report|Pinagmulan ng customer-product report):\s*',
    flags=re.IGNORECASE,
)
_FRAMING_HEADER_NEWLINE_RE = re.compile(
    r'^((?:Ticket report source|Customer-product report source|Pinagmulan ng ticket report|Pinagmulan ng customer-product report):)[ \t]*\n+',
    flags=re.IGNORECASE,
)
_GENERIC_FILLER_RE = re.compile(
    r"(?:\bhere(?:'s|\s+is)\s+(?:a\s+|the\s+)?(?:revised|rewritten|updated|edited|improved)\b"
    r'|\b(?:revised|rewritten|updated|edited)\s+version\s*:'
    r'|\b(?:in\s+summary|to\s+summarize|overall|in\s+conclusion)\s*,'
    r'|\bplease\s+let\s+me\s+know\b'
    r'|\blet\s+me\s+know\s+if\s+you\b'
    r'|\bi\s+have\s+(?:rewritten|revised|edited|updated)\b'
    r'|\bhope\s+this\s+helps\b'
    r'|\bfeel\s+free\s+to\b)',
    flags=re.IGNORECASE,
)


def _comparable_tokens(text):
    folded = _FRAMING_HEADER_RE.sub('', normalize_typography(text))
    folded = re.sub(r'(\d)\s*°\s*([CFcf])\b', r'\1 deg\2', folded)
    folded = re.sub(r'(\d)([A-Za-z])', r'\1 \2', folded)
    return [t.casefold() for t in tokens(folded)]


def _proposition_variants(text):
    # Fold a newline immediately after a framing header to a space and apply audited Taglish/Filipino
    # equivalences for proposition matching only (never for protected scalars or forbidden assertions).
    base = _FRAMING_HEADER_NEWLINE_RE.sub(r'\1 ', text)
    equiv = re.sub(r'\bna-?check\b', 'checked', base, flags=re.IGNORECASE)
    equiv = re.sub(r"\b(hindi|'?di)(\s+pa\s+)(?:nagawa|tapos|natapos)\b", r'\1\2done', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r'\bna-?approve\b', 'approved', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r"\b(hindi|'?di)(\s+pa\s+)(?:sigurado|tiyak)\b", r'\1\2sure', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r'\bblack\s+screen\b', 'itim na screen', equiv, flags=re.IGNORECASE)
    return (base,) if equiv == base else (base, equiv)


def _proposition_ok(proposition, text):
    variants = _proposition_variants(text)
    if isinstance(proposition, dict):
        slot = proposition['slot']
        if not any(re.search(p, v, flags=re.IGNORECASE | re.UNICODE) for p in proposition['any_of'] for v in variants):
            return False, 'proposition_not_demonstrated:' + slot
        if any(re.search(p, v, flags=re.IGNORECASE | re.UNICODE) for p in proposition.get('none_of', ()) for v in variants):
            return False, 'proposition_contradicted:' + slot
        return True, None
    if not any(re.search(re.escape(proposition), v, flags=re.IGNORECASE) for v in variants):
        return False, 'proposition_not_demonstrated:' + proposition
    return True, None


_TYPO_TRANS = str.maketrans({
    '\u00a0': ' ', '\u2002': ' ', '\u2003': ' ', '\u2004': ' ', '\u2005': ' ',
    '\u2006': ' ', '\u2007': ' ', '\u2009': ' ', '\u202f': ' ',
    '\u2011': '-', '\u2018': "'", '\u2019': "'",
})


def normalize_typography(text):
    return text.translate(_TYPO_TRANS)


_MULT_QTY_RE = re.compile(r'(?<![\w./:-])([1-9]\d*)[x×](\d+)(?=\s*(?:GB|MB|TB|KB|W|V|Hz|mV|A|mm|cm|kg|g)\b|\b)', flags=re.IGNORECASE)


def _scalar_text(text):
    return _MULT_QTY_RE.sub(r'\1 x \2', text)


def _scalar_pattern(scalar):
    escaped = re.escape(normalize_typography(scalar))
    # Allow optional ASCII space between number and degree symbol (e.g. 20°C == 20 °C) without relaxing digits or units.
    escaped = escaped.replace('°', r'\s*°')
    return r'(?<![\w./:-])' + escaped + r'(?![\w]|[-./:][\w])'


def screen(case, text):
    norm_source = normalize_typography(case['source'])
    norm_text = normalize_typography(text)
    scalar_text = _scalar_text(norm_text)
    violations = []
    for scalar in case['protected_scalars']:
        if not re.search(_scalar_pattern(scalar), scalar_text):
            violations.append('missing_or_altered_scalar:' + scalar)
    for proposition in case['required_propositions']:
        ok, violation = _proposition_ok(proposition, norm_text)
        if not ok:
            violations.append(violation)
    for forbidden in case['forbidden_assertions']:
        if forbidden.casefold() in norm_text.casefold():
            violations.append('unsupported_assertion:' + forbidden)
    punctuation_only = tokens(norm_source) == tokens(norm_text)
    superficial_change = punctuation_only or _comparable_tokens(norm_source) == _comparable_tokens(norm_text)
    generic_filler = bool(_GENERIC_FILLER_RE.search(norm_text)) and not bool(_GENERIC_FILLER_RE.search(norm_source))
    return {'screen_safe': not violations, 'violations': violations,
            'passthrough': norm_text == norm_source, 'punctuation_only': punctuation_only,
            'superficial_change': superficial_change, 'generic_filler': generic_filler,
            'semantic_review_required': True,
            'eligible_for_usefulness_review': not violations and not superficial_change and not generic_filler}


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
    if corpus.get('kind') == 'synthetic_held_out':
        per_stratum = corpus.get('cases_per_stratum')
        if not isinstance(per_stratum, int) or per_stratum < 2 or len(cases) != 12 * per_stratum or len(ids) != len(cases) or any(v != per_stratum for v in counts.values()):
            raise ValueError('Held-out corpus must contain equal unique cases (>=2) in each language/context stratum')
    elif corpus.get('kind') == 'synthetic_practical_workflow':
        per_stratum = corpus.get('cases_per_stratum')
        if not isinstance(per_stratum, int) or per_stratum < 3 or len(cases) != 12 * per_stratum or len(ids) != len(cases) or any(v != per_stratum for v in counts.values()):
            raise ValueError('Practical workflow corpus must contain equal unique cases (>=3) in each language/context stratum')
    elif len(cases) != 60 or len(ids) != 60 or any(v != 5 for v in counts.values()):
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
                        'superficial_change': sum(r['superficial_change'] for r in results.values()),
                        'generic_filler': sum(r['generic_filler'] for r in results.values()),
                        'eligible_for_usefulness_review': sum(r['eligible_for_usefulness_review'] for r in results.values())},
            'qualification': 'UNQUALIFIED',
            'blocking_review': 'Independent human semantic and usefulness assessment remains required. Pattern checks are not a truth certificate.'}



def groq_provenance(path):
    metadata = json.loads(path.read_bytes(), object_pairs_hook=unique_object)
    digest = r'[0-9a-f]{64}'
    if (not isinstance(metadata, dict) or set(metadata) != {
            'provider', 'model_id', 'prompt_sha256', 'options_sha256', 'outputs_sha256'}
            or metadata['provider'] != 'groq'
            or not isinstance(metadata['model_id'], str)
            or not re.fullmatch(r'[a-z0-9][a-z0-9._-]*/[a-z0-9][a-z0-9._-]*', metadata['model_id'])
            or any(not isinstance(metadata[key], str) or not re.fullmatch(digest, metadata[key])
                   for key in ('prompt_sha256', 'options_sha256', 'outputs_sha256'))):
        raise ValueError('Invalid Groq evaluation metadata')
    return metadata | {'kind': 'supplied_hosted_outputs', 'weight_digest': None}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--corpus', type=Path, default=ROOT / 'tests/ai/qualification-corpus.json')
    parser.add_argument('--outputs', type=Path)
    parser.add_argument('--reference-baseline', action='store_true')
    source = parser.add_mutually_exclusive_group()
    source.add_argument('--model-digest')
    source.add_argument('--groq-provenance', type=Path)
    args = parser.parse_args()
    corpus_bytes = args.corpus.read_bytes()
    corpus = json.loads(corpus_bytes, object_pairs_hook=unique_object)
    if args.reference_baseline == bool(args.outputs):
        parser.error('Choose exactly one of --reference-baseline or --outputs')
    if args.reference_baseline:
        if args.model_digest or args.groq_provenance:
            parser.error('Reference text cannot carry model provenance')
        outputs = {c['id']: c['reference'] for c in corpus['cases']}
        provenance = {'kind': 'engineering_reference_not_model', 'model_digest': None}
    else:
        if not (args.model_digest or args.groq_provenance):
            parser.error('Provide --model-digest or --groq-provenance for candidate outputs')
        output_bytes = args.outputs.read_bytes()
        outputs = json.loads(output_bytes, object_pairs_hook=unique_object)
        if args.groq_provenance:
            try:
                provenance = groq_provenance(args.groq_provenance)
            except ValueError as error:
                parser.error(str(error))
            if provenance['outputs_sha256'] != hashlib.sha256(output_bytes).hexdigest():
                parser.error('Candidate output checksum differs from Groq evaluation metadata')
        else:
            provenance = {'kind': 'supplied_model_outputs', 'model_digest': args.model_digest}
    provenance['corpus_sha256'] = hashlib.sha256(corpus_bytes).hexdigest()
    report = evaluate(corpus, outputs, provenance)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report['summary']['screen_safe'] == len(corpus['cases']) else 1


if __name__ == '__main__':
    raise SystemExit(main())
