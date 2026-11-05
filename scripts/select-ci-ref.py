"""Explicit composite selection only; ordinary jobs never invoke this selector."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess

p = argparse.ArgumentParser()
p.add_argument('kind', choices=['backend', 'desktop', 'web', 'mobile'])
p.add_argument('--candidate', action='store_true', required=True)
a = p.parse_args()
manifest = json.loads(Path('infra/ci/candidates.json').read_text())
entry = manifest[a.kind]
sha = entry['sha']
if not isinstance(sha, str) or not re.fullmatch(r'[0-9a-f]{40}', sha):
    raise SystemExit('Candidate must be an immutable full SHA')
pr = str(entry['pr'])
current = subprocess.check_output(['gh', 'pr', 'view', pr, '--json', 'headRefOid', '--jq', '.headRefOid'], text=True).strip()
if current != sha:
    raise SystemExit(f'Frozen candidate {sha} differs from PR{pr} head {current}; select and review a fresh manifest explicitly')
head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
print(f'EXPLICIT COMPOSITE {a.kind}={sha}; coordinator={head}; not event-tree acceptance')
with open(os.environ['GITHUB_OUTPUT'], 'a') as f:
    f.write(f'ref={sha}\n')
with open(os.environ['GITHUB_STEP_SUMMARY'], 'a') as f:
    f.write(f'EXPLICIT COMPOSITE: coordinator `{head}`, {a.kind} `{sha}`. Not ordinary PR-head validation.\n')
