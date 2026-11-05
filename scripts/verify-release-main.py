"""Require actual successful main push verification before manual test packaging."""
import json
import os
import re
from pathlib import Path
import subprocess

def api(path):
    return json.loads(subprocess.check_output(['gh', 'api', path], text=True))
def verify(sha, ref, event_sha, repo, fetch=api):
    if not re.fullmatch('[0-9a-f]{40}', sha) or ref != 'refs/heads/main' or sha != event_sha:
        raise ValueError('Manual packaging requires the exact current main SHA')
    if fetch(f'repos/{repo}/git/ref/heads/main')['object']['sha'] != sha:
        raise ValueError('Selected main SHA is stale')
    checks = fetch(f'repos/{repo}/commits/{sha}/check-runs?per_page=100')['check_runs']
    for name in ('repository', 'api', 'windows'):
        matches = [x for x in checks if x['name'] == name and x.get('app', {}).get('id') == 15368]
        if not matches or max(matches, key=lambda x: x['id'])['conclusion'] != 'success':
            raise ValueError(f'Current main required check is not successful: {name}')
    runs = fetch(f'repos/{repo}/actions/runs?head_sha={sha}&event=push&per_page=100')['workflow_runs']
    actual = [row for row in runs if row.get('head_sha') == sha and row.get('event') == 'push' and row.get('head_branch') == 'main']
    latest = {}
    for row in actual:
        key = row.get('workflow_id', row['name'])
        if key not in latest or row['id'] > latest[key]['id']: latest[key] = row
    if any(row['conclusion'] != 'success' for row in latest.values()):
        raise ValueError('A current main push workflow is failed, missing or pending')
    required = ['Bootstrap integrity', 'Backend compilation and integration', 'Event-tree client verification']
    if (Path(__file__).resolve().parents[1] / '.github/workflows/backend-evidence.yml').is_file():
        required.append('Backend supplemental evidence')
    for name in required:
        matches = [x for x in runs if x['name'] == name and x.get('head_sha') == sha and x.get('event') == 'push' and x.get('head_branch') == 'main']
        if not matches or max(matches, key=lambda x: x['id'])['conclusion'] != 'success':
            raise ValueError(f'Actual main push workflow is not successful: {name}')

if __name__ == '__main__':
    try:
        verify(os.environ.get('RELEASE_SOURCE_SHA', ''), os.environ.get('GITHUB_REF'), os.environ.get('GITHUB_SHA'), os.environ['GITHUB_REPOSITORY'])
    except ValueError as error:
        raise SystemExit(str(error))
    print('Verified current main push workflows; composite results were not used.')
