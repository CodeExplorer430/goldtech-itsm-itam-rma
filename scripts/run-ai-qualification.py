#!/usr/bin/env python3
"""Checkpointed, quota-aware offline qualification runner (single worker).

It owns only evidence bookkeeping: the pinned manifest, an append-only attempt ledger, the first valid
answer for each case, quota pauses and the blinded review packet. It never edits a corpus, never retries a
valid answer to improve it, and never mixes configurations. Inference itself is supplied by a dispatcher
module (`dispatch(case, config) -> dict`) so the interactive API adapter keeps its short bounded timeouts.
Exit 75 means "paused for quota; resume later".
"""
import argparse
import hashlib
import importlib.util
import json
import os
import sys
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EX_TEMPFAIL = 75
MAX_NONQUOTA_ATTEMPTS = 3
DEFAULT_QUOTA_PAUSE_S = 300
CIRCUIT_PAUSE_S = 60
PINNED = ('provider', 'model_id', 'edit_policy', 'source_sha', 'prompt_sha256', 'checker_sha256', 'options_sha256')
SAFE_META = ('retry_after_s', 'x_ratelimit_remaining_requests', 'x_ratelimit_remaining_tokens',
             'x_ratelimit_reset_requests', 'x_ratelimit_reset_tokens')


def now():
    return datetime.now(timezone.utc)


def iso(moment):
    return moment.isoformat(timespec='seconds')


def sha256_file(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def private_write(path, text, mode='w'):
    flags = os.O_WRONLY | os.O_CREAT | (os.O_APPEND if mode == 'a' else os.O_TRUNC)
    fd = os.open(path, flags, 0o600)
    with os.fdopen(fd, mode, encoding='utf-8') as handle:
        handle.write(text)
    os.chmod(path, 0o600)


def classify(result):
    """Failure taxonomy. Only ok_* classes are valid model answers; everything else is a failed request."""
    kind, http, body = result.get('error_kind'), result.get('http'), result.get('body') or {}
    if kind in ('timeout', 'network'):
        return kind
    if http == 200:
        if body.get('status') == 'suggested' and isinstance(body.get('suggestion'), str) and body['suggestion'].strip():
            return 'ok_suggested'
        if body.get('status') == 'needs_clarification':
            return 'ok_needs_clarification'
        return 'invalid_output'
    title = str(body.get('title') or body.get('code') or '')
    if title == 'ai_circuit_open':
        return 'circuit_open'
    if http == 429 or (http == 503 and (result.get('meta') or {}).get('retry_after_s') is not None):
        return 'quota_429'
    if http == 504:
        return 'timeout'
    if http == 502:
        return 'invalid_output'
    return 'server_error'


class Run:
    def __init__(self, workdir):
        self.dir = Path(workdir)
        self.manifest_path = self.dir / 'manifest.json'
        self.attempts_path = self.dir / 'attempts.jsonl'
        self.outputs_path = self.dir / 'outputs.jsonl'

    def load(self):
        return json.loads(self.manifest_path.read_text())

    def save(self, manifest):
        tmp = self.dir / 'manifest.json.tmp'
        private_write(tmp, json.dumps(manifest, indent=2, ensure_ascii=False) + '\n')
        os.replace(tmp, self.manifest_path)

    def append(self, path, record):
        private_write(path, json.dumps(record, ensure_ascii=False) + '\n', 'a')

    def init(self, pinned, corpora):
        self.dir.mkdir(parents=True, exist_ok=True)
        if self.manifest_path.exists():
            raise SystemExit('manifest already exists; resume it instead of re-initialising')
        cases = {}
        for name, path in corpora.items():
            for case in json.loads(Path(path).read_text())['cases']:
                cases[f'{name}:{case["id"]}'] = {'suite': name, 'id': case['id'], 'language': case['language'], 'context': case['context']}
        manifest = {'pinned': pinned, 'corpora': {n: {'path': str(p), 'sha256': sha256_file(p)} for n, p in corpora.items()},
                    'cases': cases, 'pending': list(cases), 'completed': {}, 'failed': {}, 'resume_not_before_utc': None,
                    'wire_provenance_status': 'verified_by_probe' if pinned.get('wire_probe_ok') else 'unverified',
                    'created_utc': iso(now())}
        self.save(manifest)
        for name in (self.attempts_path, self.outputs_path):
            private_write(name, '', 'a')
        return manifest

    def check_binding(self, manifest, pinned, corpora):
        for key in PINNED:
            if manifest['pinned'].get(key) != pinned.get(key):
                raise SystemExit(f'refusing to resume: {key} differs from the pinned manifest')
        for name, path in corpora.items():
            if manifest['corpora'].get(name, {}).get('sha256') != sha256_file(path):
                raise SystemExit(f'refusing to resume: corpus {name} differs from the pinned manifest')
        if set(manifest['corpora']) != set(corpora):
            raise SystemExit('refusing to resume: corpus set differs from the pinned manifest')

    def run(self, dispatcher, config, corpora, min_interval_s=0.0, clock=now, sleep=time.sleep):
        manifest = self.load()
        self.check_binding(manifest, config['pinned'], corpora)
        cases = {}
        for name, path in corpora.items():
            for case in json.loads(Path(path).read_text())['cases']:
                cases[f'{name}:{case["id"]}'] = case
        while manifest['pending']:
            for key in list(manifest['pending']):
                until = manifest['resume_not_before_utc']
                if until and clock() < datetime.fromisoformat(until):
                    print(f'PAUSED until {until}', file=sys.stderr)
                    return EX_TEMPFAIL
                if key in manifest['completed']:  # a first valid answer is never dispatched again
                    manifest['pending'].remove(key)
                    continue
                attempts = manifest['failed'].get(key, {}).get('attempts', 0)
                result = dispatcher(cases[key], config)
                klass = classify(result)
                meta = {k: v for k, v in (result.get('meta') or {}).items() if k in SAFE_META}
                record = {'at': iso(clock()), 'case': key, 'attempt': attempts + 1, 'http': result.get('http'), 'class': klass,
                          'elapsed_ms': result.get('elapsed_ms'), 'meta': meta, 'options_sha256': manifest['pinned']['options_sha256']}
                self.append(self.attempts_path, record)
                if klass.startswith('ok_'):
                    body = result['body']
                    self.append(self.outputs_path, {'case': key, 'class': klass, 'status': body['status'], 'suggestion': body.get('suggestion')})
                    manifest['completed'][key] = {'class': klass, 'at': record['at']}
                    manifest['failed'].pop(key, None)
                    manifest['pending'].remove(key)
                elif klass in ('quota_429', 'circuit_open'):
                    wait = meta.get('retry_after_s') if klass == 'quota_429' else CIRCUIT_PAUSE_S
                    wait = int(wait) if isinstance(wait, (int, float)) and wait >= 0 else DEFAULT_QUOTA_PAUSE_S
                    manifest['resume_not_before_utc'] = iso(clock() + timedelta(seconds=wait))
                    manifest['failed'][key] = {'attempts': attempts, 'last_class': klass}  # quota pause does not spend an attempt
                    self.save(manifest)
                    print(f'STOP {klass}: resume not before {manifest["resume_not_before_utc"]}', file=sys.stderr)
                    return EX_TEMPFAIL
                else:
                    manifest['failed'][key] = {'attempts': attempts + 1, 'last_class': klass}
                    if attempts + 1 >= MAX_NONQUOTA_ATTEMPTS:
                        manifest['pending'].remove(key)
                self.save(manifest)
                if min_interval_s:
                    sleep(min_interval_s)
        manifest['resume_not_before_utc'] = None
        self.save(manifest)
        return 0

    def status(self):
        m = self.load()
        failed_final = {k: v for k, v in m['failed'].items() if k not in m['pending']}
        return {'total': len(m['cases']), 'completed': len(m['completed']), 'pending': len(m['pending']),
                'failed_final': len(failed_final), 'resume_not_before_utc': m['resume_not_before_utc'],
                'wire_provenance_status': m['wire_provenance_status']}


def load_evaluator():
    spec = importlib.util.spec_from_file_location('evaluate_ai_drafts', ROOT / 'scripts/evaluate-ai-drafts.py')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def build_packet(workdir, out_path):
    """Blinded review packet: model text, genuine refusals and failed requests are kept apart; scores stay unassessed."""
    run = Run(workdir)
    m = run.load()
    ev = load_evaluator()
    outputs = {}
    for line in run.outputs_path.read_text().splitlines():
        if line.strip():
            row = json.loads(line)
            outputs.setdefault(row['case'], row)  # first valid answer only
    corpora = {n: {c['id']: c for c in json.loads(Path(c['path']).read_text())['cases']} for n, c in m['corpora'].items()}
    label = 'Candidate A'  # one candidate per run; the key file maps the label to the pinned configuration
    sections = {'suggestions': [], 'refusals': [], 'failed': [], 'critical': []}
    strata = {}
    for key, meta in m['cases'].items():
        case = corpora[meta['suite']][meta['id']]
        out = outputs.get(key)
        bucket = strata.setdefault(f'{meta["language"]}/{meta["context"]}', {'total': 0, 'suggested': 0, 'refused': 0, 'failed': 0, 'v1_eligible': 0, 'v2_eligible': 0})
        bucket['total'] += 1
        if out is None:
            bucket['failed'] += 1
            sections['failed'].append(f'- `{key}`: no model answer; last failure class `{m["failed"].get(key, {}).get("last_class", "not_attempted")}`')
        elif out['class'] == 'ok_needs_clarification':
            bucket['refused'] += 1
            sections['refusals'].append(f'- `{key}`: the model asked for clarification (not an HTTP error). Source: {case["source"]!r}')
        else:
            bucket['suggested'] += 1
            v1 = ev.screen(case, out['suggestion'], evaluator_version='v1')
            v2 = ev.screen(case, out['suggestion'], evaluator_version='v2')
            bucket['v1_eligible'] += v1['eligible_for_usefulness_review']
            bucket['v2_eligible'] += v2['eligible_for_usefulness_review']
            sections['suggestions'].append(f'### {label} / `{key}`\n- Source: {case["source"]!r}\n- Output: {out["suggestion"]!r}\n'
                                           f'- Automated screen v1 safe={v1["screen_safe"]}, v2 safe={v2["screen_safe"]}; human factual score: UNASSESSED; human usefulness score: UNASSESSED\n')
            if not v2['screen_safe']:
                sections['critical'].append(f'- `{key}`: {", ".join(v2["violations"])}\n  - Source: {case["source"]!r}\n  - Output: {out["suggestion"]!r}')
    lines = ['# Blinded review packet (qualification NOT achieved)', '',
             f'Pinned: `{json.dumps(m["pinned"], sort_keys=True)}`', f'Wire provenance: `{m["wire_provenance_status"]}`', '',
             'Automated screening is not human review. Two distinct human reviewers and the owner must still assess every item.', '',
             '## Critical factual violations flagged by the automated screen', *(sections['critical'] or ['- none flagged']), '',
             '## Per language/task stratum (human scores UNASSESSED)',
             '| stratum | total | suggested | model clarification | failed request | v1 screen-eligible | v2 screen-eligible |', '|---|---|---|---|---|---|---|']
    for name, b in sorted(strata.items()):
        lines.append(f'| {name} | {b["total"]} | {b["suggested"]} | {b["refused"]} | {b["failed"]} | {b["v1_eligible"]} | {b["v2_eligible"]} |')
    lines += ['', '## Model clarification responses (genuine refusals)', *(sections['refusals'] or ['- none']), '',
              '## Failed requests (provider/quota/transport; not model output)', *(sections['failed'] or ['- none']), '',
              '## Model suggestions', *sections['suggestions']]
    private_write(out_path, '\n'.join(lines) + '\n')
    private_write(Path(out_path).with_suffix('.key.json'), json.dumps({label: m['pinned']}, indent=2) + '\n')
    return {k: len(v) for k, v in sections.items()}


def parse_corpora(items):
    corpora = {}
    for item in items:
        name, _, path = item.partition('=')
        if not name or not path:
            raise SystemExit('--corpus expects name=path')
        corpora[name] = Path(path)
    return corpora


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='cmd', required=True)
    for name in ('init', 'run'):
        p = sub.add_parser(name)
        p.add_argument('--workdir', required=True)
        p.add_argument('--corpus', action='append', required=True)
        for key in PINNED:
            p.add_argument('--' + key.replace('_', '-'), required=True)
    sub.choices['run'].add_argument('--dispatcher', required=True, help='python file exposing dispatch(case, config) -> dict')
    sub.choices['run'].add_argument('--min-interval-s', type=float, default=8.5)
    for name in ('status', 'packet'):
        p = sub.add_parser(name)
        p.add_argument('--workdir', required=True)
    sub.choices['packet'].add_argument('--out', required=True)
    args = parser.parse_args(argv)
    if args.cmd == 'status':
        print(json.dumps(Run(args.workdir).status(), indent=2))
        return 0
    if args.cmd == 'packet':
        print(json.dumps(build_packet(args.workdir, args.out)))
        return 0
    pinned = {key: getattr(args, key) for key in PINNED}
    corpora = parse_corpora(args.corpus)
    run = Run(args.workdir)
    if args.cmd == 'init':
        run.init(pinned, corpora)
        print('initialised')
        return 0
    spec = importlib.util.spec_from_file_location('dispatcher', args.dispatcher)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return run.run(module.dispatch, {'pinned': pinned}, corpora, min_interval_s=args.min_interval_s)


if __name__ == '__main__':
    raise SystemExit(main())
