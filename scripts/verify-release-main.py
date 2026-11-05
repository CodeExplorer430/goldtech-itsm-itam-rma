"""Require actual successful main push verification before manual test packaging."""
import json
import os
import re
import subprocess

def api(path):
    return json.loads(subprocess.check_output(['gh', 'api', path], text=True))
sha = os.environ.get('RELEASE_SOURCE_SHA', '')
if not re.fullmatch('[0-9a-f]{40}', sha) or os.environ.get('GITHUB_REF') != 'refs/heads/main' or sha != os.environ.get('GITHUB_SHA'):
    raise SystemExit('Manual packaging requires the exact current main SHA')
repo = os.environ['GITHUB_REPOSITORY']
if api(f'repos/{repo}/git/ref/heads/main')['object']['sha'] != sha:
    raise SystemExit('Selected main SHA is stale')
checks = api(f'repos/{repo}/commits/{sha}/check-runs?per_page=100')['check_runs']
for name in ('repository', 'api', 'windows'):
    matches = [x for x in checks if x['name'] == name]
    if not matches or max(matches, key=lambda x: x['id'])['conclusion'] != 'success':
        raise SystemExit(f'Current main required check is not successful: {name}')
runs = api(f'repos/{repo}/actions/runs?head_sha={sha}&event=push&per_page=100')['workflow_runs']
for name in ('Bootstrap integrity', 'Backend compilation and integration', 'Event-tree client verification'):
    matches = [x for x in runs if x['name'] == name]
    if not matches or max(matches, key=lambda x: x['id'])['conclusion'] != 'success':
        raise SystemExit(f'Actual main push workflow is not successful: {name}')
print('Verified current main push workflows; composite results were not used.')
