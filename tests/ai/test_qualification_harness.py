import importlib.util
import json
import os
import stat
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('harness', ROOT / 'scripts/run-ai-qualification.py')
harness = importlib.util.module_from_spec(spec)
spec.loader.exec_module(harness)

PINNED = {'provider': 'groq', 'model_id': 'qwen/qwen3.8-27b', 'edit_policy': 'bounded-v7', 'source_sha': 'a' * 40,
          'prompt_sha256': 'b' * 64, 'checker_sha256': 'c' * 64, 'options_sha256': 'd' * 64}
T0 = datetime(2026, 12, 12, 0, 0, tzinfo=timezone.utc)


def corpus(directory, name='mini', count=3):
    cases = [{'id': f'{name}-{i}', 'language': 'en', 'context': 'ticket', 'source': f'PC-00{i} restart did not help.',
              'protected_scalars': [f'PC-00{i}'], 'required_propositions': [], 'forbidden_assertions': []} for i in range(count)]
    path = Path(directory) / f'{name}.json'
    path.write_text(json.dumps({'cases': cases}))
    return path


def ok(text='PC-000 restart did not help.'):
    return {'http': 200, 'body': {'status': 'suggested', 'suggestion': text}, 'elapsed_ms': 10, 'meta': {}}


class Clock:
    def __init__(self):
        self.t = T0

    def __call__(self):
        return self.t


class HarnessTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.dir = Path(self.tmp.name) / 'run'
        self.corpora = {'mini': corpus(self.tmp.name)}
        self.run_ = harness.Run(self.dir)
        self.run_.init(PINNED, self.corpora)
        self.config = {'pinned': dict(PINNED)}
        self.clock = Clock()

    def go(self, dispatcher, **kw):
        return self.run_.run(dispatcher, self.config, self.corpora, clock=self.clock, sleep=lambda _s: None, **kw)

    def attempts(self):
        return [json.loads(x) for x in self.run_.attempts_path.read_text().splitlines()]

    def test_files_are_private_and_start_fully_pending(self):
        for path in (self.run_.manifest_path, self.run_.attempts_path, self.run_.outputs_path):
            self.assertEqual(0o600, stat.S_IMODE(os.stat(path).st_mode))
        self.assertEqual({'total': 3, 'completed': 0, 'pending': 3, 'failed_final': 0, 'resume_not_before_utc': None,
                          'wire_provenance_status': 'unverified'}, self.run_.status())

    def test_every_valid_answer_is_recorded_once_and_never_redispatched(self):
        calls = []
        self.assertEqual(0, self.go(lambda c, _: calls.append(c['id']) or ok(f'first {c["id"]}')))
        self.assertEqual(3, len(calls))
        self.assertEqual(0, self.go(lambda c, _: calls.append(c['id']) or ok('SECOND TRY')))
        self.assertEqual(3, len(calls), 'completed cases must not be sent again')
        texts = [json.loads(x)['suggestion'] for x in self.run_.outputs_path.read_text().splitlines()]
        self.assertTrue(all(t.startswith('first ') for t in texts))

    def test_quota_stops_dispatch_pauses_and_honours_retry_after(self):
        calls = []

        def dispatcher(case, _config):
            calls.append(case['id'])
            if len(calls) == 2:
                return {'http': 503, 'body': {'title': 'ai_unavailable'}, 'meta': {'retry_after_s': 146, 'x_ratelimit_remaining_tokens': 0}}
            return ok()

        self.assertEqual(75, self.go(dispatcher))
        self.assertEqual(2, len(calls), 'no further request after a quota response')
        status = self.run_.status()
        self.assertEqual((1, 2), (status['completed'], status['pending']))
        self.assertEqual((T0 + timedelta(seconds=146)).isoformat(timespec='seconds'), status['resume_not_before_utc'])
        # Resuming too early dispatches nothing.
        self.clock.t = T0 + timedelta(seconds=100)
        self.assertEqual(75, self.go(lambda *_: self.fail('must not dispatch while paused')))
        # After the reset time the run continues with only the missing cases.
        self.clock.t = T0 + timedelta(seconds=147)
        later = []
        self.assertEqual(0, self.go(lambda c, _: later.append(c['id']) or ok()))
        self.assertEqual(2, len(later))
        self.assertEqual(3, self.run_.status()['completed'])
        recorded = [a for a in self.attempts() if a['class'] == 'quota_429']
        self.assertEqual(1, len(recorded))
        self.assertEqual({'retry_after_s': 146, 'x_ratelimit_remaining_tokens': 0}, recorded[0]['meta'])

    def test_quota_without_retry_after_uses_a_conservative_default(self):
        self.assertEqual(75, self.go(lambda *_: {'http': 429, 'body': {'title': 'ai_unavailable'}, 'meta': {}}))
        self.assertEqual((T0 + timedelta(seconds=300)).isoformat(timespec='seconds'), self.run_.status()['resume_not_before_utc'])

    def test_open_circuit_is_a_distinct_class_with_its_own_short_pause(self):
        self.assertEqual(75, self.go(lambda *_: {'http': 503, 'body': {'title': 'ai_circuit_open'}, 'meta': {}}))
        self.assertEqual('circuit_open', self.attempts()[0]['class'])
        self.assertEqual((T0 + timedelta(seconds=60)).isoformat(timespec='seconds'), self.run_.status()['resume_not_before_utc'])

    def test_failure_taxonomy(self):
        c = harness.classify
        self.assertEqual('ok_suggested', c(ok()))
        self.assertEqual('ok_needs_clarification', c({'http': 200, 'body': {'status': 'needs_clarification', 'suggestion': ''}}))
        self.assertEqual('invalid_output', c({'http': 200, 'body': {'status': 'suggested', 'suggestion': '  '}}))
        self.assertEqual('invalid_output', c({'http': 502, 'body': {'title': 'ai_invalid_output'}}))
        self.assertEqual('timeout', c({'http': 504, 'body': {}}))
        self.assertEqual('timeout', c({'error_kind': 'timeout'}))
        self.assertEqual('network', c({'error_kind': 'network'}))
        self.assertEqual('server_error', c({'http': 503, 'body': {'title': 'ai_unavailable'}, 'meta': {}}))
        self.assertEqual('quota_429', c({'http': 429, 'body': {}}))

    def test_nonquota_failures_are_bounded_and_a_poor_valid_answer_is_not_retried(self):
        seen = {}

        def dispatcher(case, _config):
            seen[case['id']] = seen.get(case['id'], 0) + 1
            if case['id'] == 'mini-0':
                return {'http': 503, 'body': {'title': 'ai_unavailable'}, 'meta': {}}
            return ok('x')  # a valid but unhelpful answer stays as the single recorded answer

        self.assertEqual(0, self.go(dispatcher))
        self.assertEqual({'mini-0': 3, 'mini-1': 1, 'mini-2': 1}, seen)
        status = self.run_.status()
        self.assertEqual((2, 0, 1), (status['completed'], status['pending'], status['failed_final']))

    def test_a_changed_configuration_or_corpus_cannot_resume(self):
        for key in harness.PINNED:
            with self.subTest(key=key):
                config = {'pinned': {**PINNED, key: 'different'}}
                with self.assertRaises(SystemExit):
                    self.run_.run(lambda *_: ok(), config, self.corpora, clock=self.clock)
        (self.corpora['mini']).write_text(json.dumps({'cases': []}))
        with self.assertRaises(SystemExit):
            self.go(lambda *_: ok())

    def test_a_second_init_never_overwrites_evidence(self):
        with self.assertRaises(SystemExit):
            self.run_.init(PINNED, self.corpora)

    def test_unsafe_provider_metadata_is_not_persisted(self):
        result = {'http': 429, 'body': {}, 'meta': {'retry_after_s': 5, 'authorization': 'Bearer SECRET', 'x_provider_note': 'LEAK'}}
        self.go(lambda *_: result)
        text = self.run_.attempts_path.read_text()
        self.assertNotIn('SECRET', text)
        self.assertNotIn('LEAK', text)

    def test_packet_separates_suggestions_refusals_and_failed_requests(self):
        def dispatcher(case, _config):
            if case['id'] == 'mini-0':
                return ok('PC-000 restart did not help.')
            if case['id'] == 'mini-1':
                return {'http': 200, 'body': {'status': 'needs_clarification', 'suggestion': ''}}
            return {'http': 503, 'body': {'title': 'ai_unavailable'}, 'meta': {}}

        self.go(dispatcher)
        out = Path(self.tmp.name) / 'packet.md'
        counts = harness.build_packet(self.dir, out)
        self.assertEqual({'suggestions': 1, 'refusals': 1, 'failed': 1, 'critical': 0}, counts)
        text = out.read_text()
        self.assertIn('## Model clarification responses (genuine refusals)', text)
        self.assertIn('## Failed requests (provider/quota/transport; not model output)', text)
        self.assertIn('human usefulness score: UNASSESSED', text)
        self.assertIn('qualification NOT achieved', text)
        failed_section = text.split('## Failed requests')[1].split('## Model suggestions')[0]
        self.assertIn('mini:mini-2', failed_section)
        self.assertNotIn('mini:mini-1', failed_section)
        self.assertEqual(0o600, stat.S_IMODE(os.stat(out).st_mode))
        self.assertTrue(out.with_suffix('.key.json').exists())

    def test_packet_lists_a_critical_factual_violation(self):
        self.go(lambda c, _: ok('PC-999 restart did not help.'))
        counts = harness.build_packet(self.dir, Path(self.tmp.name) / 'p.md')
        self.assertEqual(3, counts['critical'])


if __name__ == '__main__':
    unittest.main()
