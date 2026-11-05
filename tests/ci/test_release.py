import copy
import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch
spec = importlib.util.spec_from_file_location('release_guard', Path(__file__).resolve().parents[2] / 'scripts/verify-release-main.py')
guard = importlib.util.module_from_spec(spec)
spec.loader.exec_module(guard)

class MainReleaseTests(unittest.TestCase):
    def test_main_gate_rejects_stale_spoofed_missing_and_candidate_evidence(self):
        sha = 'a' * 40
        checks = [{'name': name, 'id': i, 'conclusion': 'success', 'app': {'id': 15368}} for i, name in enumerate(('repository', 'api', 'windows'))]
        runs = [{'name': name, 'id': i, 'conclusion': 'success', 'head_sha': sha, 'event': 'push', 'head_branch': 'main'} for i, name in enumerate(('Bootstrap integrity', 'Backend compilation and integration', 'Event-tree client verification'))]
        def evaluate(current, check_rows, workflow_rows, ref='refs/heads/main', supplemental=False):
            def fetch(path):
                if '/git/ref/' in path: return {'object': {'sha': current}}
                if '/check-runs?' in path: return {'check_runs': check_rows}
                return {'workflow_runs': workflow_rows}
            with patch.object(guard.Path, 'is_file', return_value=supplemental):
                guard.verify(sha, ref, sha, 'synthetic/repo', fetch)
        evaluate(sha, checks, runs)
        with self.assertRaises(ValueError): evaluate(sha, checks, runs, supplemental=True)
        supplemental_runs = copy.deepcopy(runs) + [{'name':'Backend supplemental evidence','id':999,'conclusion':'success','head_sha':sha,'event':'push','head_branch':'main'}]
        evaluate(sha, checks, supplemental_runs, supplemental=True)
        spoofed = copy.deepcopy(checks); spoofed[1]['app']['id'] = 1
        candidates = copy.deepcopy(runs)
        for run in candidates: run['event'] = 'pull_request'
        failed_extra = copy.deepcopy(runs) + [{'name':'Backend supplemental evidence','id':999,'conclusion':'failure','head_sha':sha,'event':'push','head_branch':'main'}]
        for current, rows, jobs, ref in [('b' * 40, checks, runs, 'refs/heads/main'), (sha, checks[:-1], runs, 'refs/heads/main'), (sha, spoofed, runs, 'refs/heads/main'), (sha, checks, candidates, 'refs/heads/main'), (sha, checks, failed_extra, 'refs/heads/main'), (sha, checks, runs, 'refs/heads/feature')]:
            with self.subTest(current=current, ref=ref), self.assertRaises(ValueError): evaluate(current, rows, jobs, ref)
