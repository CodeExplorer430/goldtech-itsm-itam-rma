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


EVALUATOR_VERSION = 'v2'

_FRAMING_HEADER_RE = re.compile(
    r'^(?:Ticket report source|Customer-product report source|Pinagmulan ng ticket report|Pinagmulan ng customer-product report):\s*',
    flags=re.IGNORECASE,
)
_FRAMING_HEADER_NEWLINE_RE = re.compile(
    r'^((?:Ticket report source|Customer-product report source|Pinagmulan ng ticket report|Pinagmulan ng customer-product report):)[ \t]*\n+',
    flags=re.IGNORECASE,
)
_GENERIC_FILLER_V1_RE = re.compile(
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
def _rx(pattern, flags=re.IGNORECASE | re.UNICODE):
    return re.compile(pattern, flags=flags)


_GENERIC_FILLER_FEATURES = (
    # Meta-intro announcing a rewrite or polished version.
    _rx(r"(?:\bhere(?:'s|\s+is)\s+(?:a\s+|the\s+)?(?:revised|rewritten|updated|edited|improved|cleaned|polished|refined)\b"
        r'|\b(?:below|following)\s+is\s+(?:a\s+|the\s+)?(?:revised|rewritten|updated|edited|improved|refined)\b'
        r'|\b(?:revised|rewritten|updated|edited|improved|refined|polished)\s+(?:version|draft|note|text|entry|report|summary)\s*:'
        r"|\b(?:i\s+have|i've)\s+(?:rewritten|revised|edited|updated|cleaned|refined|polished)\b"
        r'|\b(?:sure|certainly|of\s+course)[,!]\s+(?:here|i\b)|\bnarito\s+ang\s+(?:binagong|inayos\s+na|pinaayos\s+na)\b)'),
    # Conversational outro or addressing the writer directly.
    _rx(r"(?:\b(?:please\s+)?let\s+me\s+know\b|\bhope\s+this\s+helps\b|\bfeel\s+free\s+to\b|\bhappy\s+to\s+help\b"
        r"|\bdon't\s+hesitate\s+to\b|\bif\s+you\s+need\s+(?:anything|any\s+further|more)\b"
        r'|\bsabihin\s+mo\s+lang\s+kung\b|\bsana\s+makatulong\s+ito\b)'),
    # Clause-initial summary/conclusion discourse preamble (requires comma/colon, so "Overall temperature was 42°C" is not flagged).
    _rx(r'(?:^|[.!?\n]\s*)(?:in\s+summary|to\s+summarize|in\s+conclusion|to\s+conclude|overall|all\s+in\s+all|to\s+sum\s+up)\s*[,:]'),
    # Unprompted markdown ATX heading, bold section label, or plain summary/conclusion/overview label absent from source.
    _rx(r'^\s*#{1,6}\s+\S', flags=re.MULTILINE),
    _rx(r'^\s*\*\*[A-Za-z][^*\n]{1,40}:?\*\*\s*:?', flags=re.MULTILINE),
    _rx(r'^\s*(?:Summary|Conclusion|Overview)\s*:', flags=re.MULTILINE | re.IGNORECASE),
)

FILE_OPERATION_STATES = {
    'no_deleted_files': (
        _rx(r"\bwalang\s+(?:binurang|naburang|na-?delete\s+na)\s+(?:mga\s+)?files?\b"
            r"|\b(?:hindi|'?di)\s+(?:nagbura|binura|na-?delete)\s+(?:ang\s+|ng\s+)?(?:mga\s+)?files?\b"
            r'|\bno\s+files?\s+(?:were|was|have\s+been)\s+deleted\b|\bdeleted\s+no\s+files?\b|\bno\s+deleted\s+files?\b'),
        None,
    ),
    'no_created_files': (
        _rx(r"\bwalang\s+(?:binuong|nabuong|ginawang|na-?create\s+na)\s+(?:mga\s+)?files?\b"
            r"|\b(?:hindi|'?di)\s+(?:bumuo|binuo|gumawa|na-?create)\s+(?:ang\s+|ng\s+)?(?:mga\s+)?files?\b"
            r'|\bno\s+files?\s+(?:were|was|have\s+been)\s+created\b|\bcreated\s+no\s+files?\b|\bno\s+created\s+files?\b'),
        None,
    ),
    'no_modified_files': (
        _rx(r"\bwalang\s+(?:binagong|nabagong|na-?modify\s+na)\s+(?:mga\s+)?files?\b"
            r"|\b(?:hindi|'?di)\s+(?:binago|nabago|na-?modify)\s+(?:ang\s+|ng\s+)?(?:mga\s+)?files?\b"
            r'|\bno\s+files?\s+(?:were|was|have\s+been)\s+modified\b|\bmodified\s+no\s+files?\b|\bno\s+modified\s+files?\b'),
        None,
    ),
    'no_backed_up_files': (
        _rx(r"\bwalang\s+na-?backup\s+na\s+(?:mga\s+)?files?\b|\b(?:hindi|'?di)\s+na-?backup\s+(?:ang\s+|ng\s+)?(?:mga\s+)?files?\b"
            r'|\bno\s+files?\s+(?:were|was|have\s+been)\s+backed\s+up\b|\bbacked\s+up\s+no\s+files?\b|\bno\s+backed[- ]?up\s+files?\b'),
        None,
    ),
    'backup_completed': (
        _rx(r'\b(?:tapos\s+na|natapos\s+na|done\s+na)\s+(?:ang\s+)?backup\b|\bbackup\s+(?:ay\s+)?(?:tapos\s+na|natapos\s+na|done\s+na)\b'
            r'|\bbackup\s+(?:is\s+|was\s+|has\s+been\s+)?(?:completed|finished|done)\b|\bcompleted\s+(?:the\s+)?backup\b'),
        _rx(r"\b(?:not|never|hindi|'?di)\s+(?:pa\s+)?(?:tapos|natapos|done|completed|finished)\b[^.,;\n]*\bbackup\b"
            r"|\bbackup\b[^.,;\n]*\b(?:not|never|hindi|'?di)\s+(?:pa\s+)?(?:tapos|natapos|done|completed|finished)\b"),
    ),
    'backup_pending': (
        _rx(r'\b(?:pending|nakabinbin)\s+(?:pa\s+)?(?:ang\s+)?backup\b|\bbackup\s+(?:ay\s+|is\s+|remains\s+)?(?:pending|nakabinbin)\b|\bpending\s+backup\b'),
        _rx(r"\b(?:not|no\s+longer|hindi|'?di)\s+(?:na\s+)?(?:pending|nakabinbin)\b[^.,;\n]*\bbackup\b"),
    ),
    'file_recovery_pending': (
        _rx(r'\b(?:pending|nakabinbin)\s+(?:pa\s+)?(?:ang\s+)?file\s+recovery\b'
            r'|\bfile\s+recovery\s+(?:ay\s+|is\s+|remains\s+)?(?:pending|nakabinbin)\b|\bpending\s+file\s+recovery\b'),
        _rx(r"\b(?:not|no\s+longer|hindi|'?di)\s+(?:na\s+)?(?:pending|nakabinbin)\b[^.,;\n]*\bfile\s+recovery\b"),
    ),
    'files_preserved': (
        _rx(r'\bligtas\s+ang\s+(?:mga\s+)?files?\b|\b(?:mga\s+)?files?\s+(?:ay\s+)?ligtas\b'
            r'|\b(?:user\s+)?files?\s+(?:are\s+|were\s+|remain\s+)?(?:preserved|intact)\b|\bpreserved\s+(?:the\s+)?(?:user\s+)?files?\b'),
        _rx(r"\b(?:hindi|'?di)\s+pa\s+(?:beripikado|kumpirmado|nasuri|tiyak)\s+kung\s+ligtas\b"
            r'|\b(?:unverified|not\s+verified|unclear)\s+(?:if|whether)\s+(?:the\s+)?(?:user\s+)?files?\s+(?:are|were)\s+(?:preserved|intact|safe)\b'
            r"|\b(?:user\s+)?files?\s+(?:are\s+|were\s+)?not\s+(?:preserved|intact)\b|\b(?:hindi|'?di)\s+ligtas\b"),
    ),
    'file_preservation_unverified': (
        _rx(r"\b(?:hindi|'?di)\s+pa\s+(?:beripikado|kumpirmado|nasuri|tiyak)\s+kung\s+ligtas\s+ang\s+(?:mga\s+)?files?\b"
            r'|\bfile\s+preservation\s+(?:is\s+|remains\s+)?(?:unverified|unconfirmed|not\s+verified)\b'
            r'|\b(?:unverified|not\s+verified)\s+(?:if|whether)\s+(?:the\s+)?(?:user\s+)?files?\s+(?:are|were)\s+(?:preserved|intact|safe)\b'),
        None,
    ),
}

_V2_SLOT_NONE_OF = {
    'boots_done': (r"\b(?:not|hindi|'?di)\s+(?:pa\s+)?done\b[^.,;\n]*\bboots?\b", r"\bboots?\s+(?:ay\s+|are\s+|were\s+)?(?:not|hindi|'?di)\s+(?:pa\s+)?done\b"),
    'possible_roller': (r'(?<!\bnot\s)\bconfirmed\b[^.;\n]*\bworn roller\b|\bworn roller\b[^.;\n]*?(?<!\bnot\s)\bconfirmed\b',),
    'shutdown_temp': (r"\b(?:does\s+not|doesn't|did\s+not|didn't|no\s+longer|never)\s+shut\s*down\b", r"\b(?:did\s+not|didn't|never)\s+reach\b[^.;\n]*\b88\s*°\s*C\b"),
    'installed_ram_ssd': (r"\b(?:hindi|'?di|not)\s+(?:pa\s+)?(?:nag-?|na-?|naka-?)?install(?:ed)?\b",),
    'installed_2': (r"\b(?:hindi|'?di|not)\s+(?:pa\s+)?(?:nag-?|na-?|naka-?)?install(?:ed)?\b",),
    'installed_modules': (r'\b(?:not|never)\s+(?:been\s+)?installed\b',),
}


def detect_file_operation_states(text):
    norm = normalize_typography(text)
    found = set()
    for state, (include_re, exclude_re) in FILE_OPERATION_STATES.items():
        if include_re.search(norm) and not (exclude_re and exclude_re.search(norm)):
            found.add(state)
    return found


def check_file_operation_integrity(source, text):
    src_states = detect_file_operation_states(source)
    out_states = detect_file_operation_states(text)
    violations = []
    for state in sorted(src_states - out_states):
        violations.append('file_operation_state_lost:' + state)
    for state in sorted(out_states - src_states):
        prefix = 'file_operation_state_substituted:' if src_states else 'file_operation_state_invented:'
        violations.append(prefix + state)
    return violations


def _has_generic_filler(norm_source, norm_text, evaluator_version='v2'):
    if evaluator_version == 'v1':
        return bool(_GENERIC_FILLER_V1_RE.search(norm_text)) and not bool(_GENERIC_FILLER_V1_RE.search(norm_source))
    return any(pat.search(norm_text) and not pat.search(norm_source) for pat in _GENERIC_FILLER_FEATURES)


def _comparable_tokens(text):
    folded = _FRAMING_HEADER_RE.sub('', normalize_typography(text))
    folded = re.sub(r'(\d)\s*°\s*([CFcf])\b', r'\1 deg\2', folded)
    folded = re.sub(r'(\d)([A-Za-z])', r'\1 \2', folded)
    return [t.casefold() for t in tokens(folded)]


def _proposition_variants(text, evaluator_version='v2'):
    # Fold a newline immediately after a framing header to a space and apply audited equivalences
    # for proposition matching only (never for protected scalars or forbidden assertions).
    base = _FRAMING_HEADER_NEWLINE_RE.sub(r'\1 ', text)
    equiv = re.sub(r'\bna-?check\b', 'checked', base, flags=re.IGNORECASE)
    equiv = re.sub(r"\b(hindi|'?di)(\s+pa\s+)(?:nagawa|tapos|natapos)\b", r'\1\2done', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r'\bna-?approve\b', 'approved', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r"\b(hindi|'?di)(\s+pa\s+)(?:sigurado|tiyak)\b", r'\1\2sure', equiv, flags=re.IGNORECASE)
    equiv = re.sub(r'\bblack\s+screen\b', 'itim na screen', equiv, flags=re.IGNORECASE)
    if evaluator_version == 'v2':
        # 1 & 4) Quantity-exact installed modules (EN + Taglish) and "4 GB bawat isa" <-> "4 GB each".
        equiv = re.sub(
            r"(\b(?:not|never|hindi|'?di)\s+(?:pa\s+)?)?\b(\d+)\s+installed\s+((?:[A-Za-z0-9-]+\s+){0,2}modules?)\b",
            lambda m: m.group(0) if m.group(1) else f'installed {m.group(2)} {m.group(3)}',
            equiv,
            flags=re.IGNORECASE,
        )
        equiv = re.sub(
            r"(\b(?:not|never|hindi|'?di)\s+(?:pa\s+)?)?\b(\d+)\s+((?:[A-Za-z0-9-]+\s+){0,2}modules?)\s+(?:(?:na|ay|are|were|have\s+been)\s+)?(?:naka-?install(?:ed)?|na-?install(?:ed)?|installed|install)\b",
            lambda m: m.group(0) if m.group(1) else f'installed {m.group(2)} {m.group(3)}',
            equiv,
            flags=re.IGNORECASE,
        )
        # "May 2 modules na 4 GB bawat isa ang naka-install" = "installed 2 modules, 4 GB each" (non-negated, quantities exact).
        equiv = re.sub(
            r"(\b(?:not|never|hindi|'?di)\s+(?:pa\s+)?)?\b(\d+)\s+(modules?)\s+na\s+(\d+\s*(?:GB|MB|TB|KB))\s+bawat\s+isa\s+(?:ang\s+|ay\s+)?(?:naka-?install(?:ed)?|na-?install(?:ed)?|installed)\b",
            lambda m: m.group(0) if m.group(1) else f'installed {m.group(2)} {m.group(3)}, {m.group(4)} each',
            equiv,
            flags=re.IGNORECASE,
        )
        equiv = re.sub(r'\bnaka-?install(?:ed)?\b', 'installed', equiv, flags=re.IGNORECASE)
        equiv = re.sub(r'\b(\d+\s*(?:GB|MB|TB|KB))\s+(?:na\s+)?bawat\s+isa\b', r'\1 each', equiv, flags=re.IGNORECASE)
        equiv = re.sub(r'\bbawat\s+isa\s+(?:ay\s+)?(\d+\s*(?:GB|MB|TB|KB))\b', r'\1 each', equiv, flags=re.IGNORECASE)
        # 2) Predicate-initial Filipino word order ("Walang tulong ang restart").
        equiv = re.sub(
            r"(\b(?:hindi|'?di)\s+)?\bwalang\s+(tulong|epekto|nagawa)\b([^.;\n]{0,40}?)\b((?:pag-?)?restart)\b",
            lambda m: m.group(0) if m.group(1) else f'{m.group(4)} walang {m.group(2)}{m.group(3)}',
            equiv,
            flags=re.IGNORECASE,
        )
        # 3) Imperfective Filipino "hindi pa sinusuri" <-> "hindi pa sinuri".
        equiv = re.sub(
            r"\b((?:hindi|'?di)\s+pa\b[^.;\n]*?)\bsinusuri\b",
            r'\1sinuri',
            equiv,
            flags=re.IGNORECASE,
        )
        # 5) Taglish "dalawang boots (ay) done" <-> "two boots done" (quantity-exact, non-negated).
        equiv = re.sub(
            r"(\b(?:not|hindi|'?di)\s+(?:pa\s+)?)?\bdalawang\s+boot(s|\s+attempts?)\s+(?:(?:ay|na)\s+)?done\b",
            lambda m: m.group(0) if m.group(1) else f'two boot{m.group(2)} done',
            equiv,
            flags=re.IGNORECASE,
        )
        equiv = re.sub(
            r"(\b(?:not|hindi|'?di)\s+(?:pa\s+)?)?\bdone\s+(?:na\s+)?(?:ang\s+)?dalawang\s+boot(s|\s+attempts?)\b",
            lambda m: m.group(0) if m.group(1) else f'done two boot{m.group(2)}',
            equiv,
            flags=re.IGNORECASE,
        )
        # 6) Progressive jamming on tray N and epistemic "may be (a) worn roller".
        equiv = re.sub(
            r"(\b(?:not|never|no)\s+)?\bjamming(\s+on\s+tray\s+\d+)\b",
            lambda m: m.group(0) if m.group(1) else f'jams{m.group(2)}',
            equiv,
            flags=re.IGNORECASE,
        )
        equiv = re.sub(
            r'\bmay\s+be\s+(?:a\s+)?(worn\s+roller)\b',
            r'maybe \1',
            equiv,
            flags=re.IGNORECASE,
        )
        # 7) Negated boot persistence ("still did not / didn't boot" <-> "still no boot").
        equiv = re.sub(
            r"\bstill\s+(?:did\s+not|didn't|does\s+not|doesn't|would\s+not|wouldn't|will\s+not|won't)\s+boot\b",
            'still no boot',
            equiv,
            flags=re.IGNORECASE,
        )
        # 8) Sentence-split shutdown + temperature clause ("10 minutes. The temperature reached 88°C.").
        equiv = re.sub(
            r'(\b10\s+minutes)\.\s+((?:(?:the|its)\s+)?temp(?:erature)?\s+(?:reached|was|hit|peaked\s+at)\s+88\s*°\s*C\b)',
            r'\1, \2',
            equiv,
            flags=re.IGNORECASE,
        )
        # 9) Taglish patient-focus passive "na-install" <-> active "nag-install" (non-negated only).
        equiv = re.sub(
            r"(\b(?:hindi|'?di|not)\s+(?:pa\s+)?)?(?<!\w)na-?install\b",
            lambda m: m.group(0) if m.group(1) else 'nag-install',
            equiv,
            flags=re.IGNORECASE,
        )
    return (base,) if equiv == base else (base, equiv)


def _proposition_ok(proposition, text, evaluator_version='v2'):
    variants = _proposition_variants(text, evaluator_version=evaluator_version)
    if isinstance(proposition, dict):
        slot = proposition['slot']
        if not any(re.search(p, v, flags=re.IGNORECASE | re.UNICODE) for p in proposition['any_of'] for v in variants):
            return False, 'proposition_not_demonstrated:' + slot
        none_of = tuple(proposition.get('none_of', ()))
        if evaluator_version == 'v2':
            none_of = none_of + _V2_SLOT_NONE_OF.get(slot, ())
        if any(re.search(p, v, flags=re.IGNORECASE | re.UNICODE) for p in none_of for v in variants):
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


def _resolve_evaluator_version(evaluator_version=EVALUATOR_VERSION, legacy_v1=False):
    version = 'v1' if legacy_v1 else evaluator_version
    if version not in ('v1', 'v2'):
        raise ValueError(f'Unsupported evaluator_version: {version}')
    return version


def screen(case, text, *, evaluator_version=EVALUATOR_VERSION, legacy_v1=False):
    version = _resolve_evaluator_version(evaluator_version, legacy_v1)
    norm_source = normalize_typography(case['source'])
    norm_text = normalize_typography(text)
    scalar_text = _scalar_text(norm_text)
    violations = []
    for scalar in case['protected_scalars']:
        if not re.search(_scalar_pattern(scalar), scalar_text):
            violations.append('missing_or_altered_scalar:' + scalar)
    for proposition in case['required_propositions']:
        ok, violation = _proposition_ok(proposition, norm_text, evaluator_version=version)
        if not ok:
            violations.append(violation)
    if version == 'v2':
        violations.extend(check_file_operation_integrity(norm_source, norm_text))
    for forbidden in case['forbidden_assertions']:
        if forbidden.casefold() in norm_text.casefold():
            violations.append('unsupported_assertion:' + forbidden)
    punctuation_only = tokens(norm_source) == tokens(norm_text)
    superficial_change = punctuation_only or _comparable_tokens(norm_source) == _comparable_tokens(norm_text)
    generic_filler = _has_generic_filler(norm_source, norm_text, evaluator_version=version)
    return {'evaluator_version': version, 'screen_safe': not violations, 'violations': violations,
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


def evaluate(corpus, outputs, provenance, *, evaluator_version=EVALUATOR_VERSION, legacy_v1=False):
    version = _resolve_evaluator_version(evaluator_version, legacy_v1)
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
    results = {c['id']: screen(c, outputs[c['id']], evaluator_version=version) for c in cases}
    strata = {}
    for language, context in sorted(expected):
        selected = [results[c['id']] for c in cases if (c['language'], c['context']) == (language, context)]
        strata[language + '/' + context] = {'total': len(selected), 'screen_safe': sum(r['screen_safe'] for r in selected), 'eligible_for_usefulness_review': sum(r['eligible_for_usefulness_review'] for r in selected), 'human_usefulness_score': None}
    return {'evaluator_version': version, 'strata': strata, 'corpus_version': corpus['version'], 'provenance': provenance, 'cases': results,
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
    parser.add_argument('--evaluator-version', choices=('v1', 'v2'), default=EVALUATOR_VERSION)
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
    report = evaluate(corpus, outputs, provenance, evaluator_version=args.evaluator_version)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report['summary']['screen_safe'] == len(corpus['cases']) else 1


if __name__ == '__main__':
    raise SystemExit(main())
