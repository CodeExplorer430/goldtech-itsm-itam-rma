"""Record source and input hashes without recording credentials or test bodies."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess

parser = argparse.ArgumentParser()
parser.add_argument('client', choices=['desktop', 'web', 'mobile'])
parser.add_argument('--root', required=True, type=Path)
parser.add_argument('--mode', choices=['event', 'candidate'], required=True)
args = parser.parse_args()
backend = Path(__file__).resolve().parents[1]
client = args.root.resolve()
def git(root, *arguments):
    return subprocess.check_output(['git', '-C', str(root), *arguments], text=True).strip()
def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()
source = git(client, 'rev-parse', 'HEAD')
manifest = json.loads((backend / 'infra/ci/candidates.json').read_text())
if args.mode == 'candidate' and source != manifest[args.client]['sha']:
    raise SystemExit('Checked-out candidate differs from reviewed source SHA')
files = [client / name for name in ['global.json', 'Directory.Build.props', 'docs/api/openapi-v1.json']]
files += list((client / ('apps/' + args.client)).rglob('packages.lock.json')) if args.client == 'desktop' else [client / ('apps/' + args.client) / ('package-lock.json' if args.client == 'web' else 'pubspec.lock')]
if any(not path.is_file() for path in files):
    raise SystemExit('Provenance input missing')
entry = {
    'mode': args.mode, 'client': args.client, 'source_sha': source,
    'source_tree': git(client, 'rev-parse', 'HEAD^{tree}'),
    'backend_sha': git(backend, 'rev-parse', 'HEAD'),
    'backend_tree': git(backend, 'rev-parse', 'HEAD^{tree}'),
    'backend_parents': git(backend, 'show', '-s', '--format=%P', 'HEAD').split(),
    'workflow_ref': os.environ.get('GITHUB_WORKFLOW_REF'),
    'run_id': os.environ.get('GITHUB_RUN_ID'), 'job': os.environ.get('GITHUB_JOB'),
    'event_sha': os.environ.get('GITHUB_SHA'),
    'input_sha256': {str(p.relative_to(client)): digest(p) for p in files},
    'inventory_sha256': digest(backend / 'infra/ci/test-inventory.json'),
    'capability_boundary': 'Asset/RMA/AI desktop modules remain demo adapters; no HTTP or interactive UI acceptance implied.'
}
output = backend / '.tmp/ci-provenance'
output.mkdir(parents=True, exist_ok=True)
(output / (args.client + '.json')).write_text(json.dumps(entry, indent=2) + '\n')
print(json.dumps(entry, indent=2))
