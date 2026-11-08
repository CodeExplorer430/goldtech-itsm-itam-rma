"""Record source and input hashes without recording credentials or test bodies."""
import argparse
import hashlib
import importlib.util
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
def load(name):
    spec = importlib.util.spec_from_file_location(name, backend / 'scripts' / (name + '.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module
reports = []
for path in sorted((backend / '.tmp').glob('desktop-unit-*/desktop-unit.trx')):
    baseline = json.loads((backend / 'infra/ci/test-inventory.json').read_text())
    count = load('check-trx').verify(path, inventory=None if 'desktop-unit-sha256' in baseline else baseline['desktop-unit'], inventory_sha256=baseline.get('desktop-unit-sha256'))
    reports.append({'kind': 'desktop-unit', 'executed': count, 'failed': 0, 'skipped': 0, 'sha256': digest(path)})
path = client / '.tmp/desktop-integration/integration.trx'
if path.exists():
    inventory = json.loads((backend / 'infra/ci/test-inventory.json').read_text())['desktop-integration']
    proof = json.loads((path.parent / 'backend-source.json').read_text())
    if not proof['composed']:
        inventory = [name for name in inventory if name.startswith('Goldtech.Desktop.Core.Tests.IntegrationTests.')]
    count = load('check-trx').verify(path, expected=len(inventory), inventory=inventory)
    if proof['actual_tests_passed'] != count or proof['failed'] or proof['skipped']:
        raise SystemExit('Backend proof disagrees with actual integration execution')
    if proof['schema_digest'] != digest(client / 'docs/api/openapi-v1.json'):
        raise SystemExit('Client contract overlay differs from tested backend')
    if args.mode == 'candidate' and proof['composed'] and proof['backend_source_sha'] != manifest['backend']['sha']:
        raise SystemExit('Tested backend differs from explicit composed candidate')
    reports.append({'kind': 'desktop-api-integration', 'executed': count, 'failed': 0, 'skipped': 0,
                    'sha256': digest(path), 'backend_source': proof})
for kind, name in [('web', 'web-tests.json'), ('mobile', 'mobile-tests.jsonl')]:
    path = client / '.tmp/verification' / name
    if path.exists():
        checker = load('verify-web-mobile')
        count = checker.validate_web_report(json.loads(path.read_text())) if kind == 'web' else checker.validate_mobile_report(path.read_text())
        reports.append({'kind': kind, 'executed': count, 'failed': 0, 'skipped': 0, 'sha256': digest(path)})
path = backend / '.tmp/desktop-smoke/result.json'
if path.exists():
    result = json.loads(path.read_text(encoding='utf-8-sig'))
    if result['outcome'] != 'PASS' or any(c['status'] not in ['PASS', 'INFO'] for c in result['checks']):
        raise SystemExit('Smoke result did not pass')
    reports.append({'kind': 'automated-windows-smoke', 'passed_checks': sum(c['status'] == 'PASS' for c in result['checks']), 'informational_checks': sum(c['status'] == 'INFO' for c in result['checks']), 'sha256': digest(path)})
def parents(root):
    # Raw commit headers preserve parents even in a depth-one checkout.
    return [line.split(' ', 1)[1] for line in git(root, 'cat-file', '-p', 'HEAD').split('\n\n', 1)[0].splitlines() if line.startswith('parent ')]
event_path = os.environ.get('GITHUB_EVENT_PATH')
event = json.loads(Path(event_path).read_text()) if event_path else {}
pull_request = event.get('pull_request', {})
coordinator_sha = git(backend, 'rev-parse', 'HEAD')
if args.mode == 'candidate':
    candidates = [backend / '.ci/backend-contract', backend / '.ci/backend']
    contract_root = next((path for path in candidates if (path / 'docs/api/openapi-v1.json').is_file()), None)
    if contract_root is None or git(contract_root, 'rev-parse', 'HEAD') != manifest['backend']['sha']:
        raise SystemExit('Explicit backend contract source checkout missing or stale')
else:
    contract_root = backend
    if source != coordinator_sha:
        raise SystemExit('Event-tree provenance cannot substitute another client revision')
for name in ['global.json', 'Directory.Build.props', 'docs/api/openapi-v1.json']:
    if digest(contract_root / name) != digest(client / name):
        raise SystemExit('Client overlay differs from explicit backend contract inputs')
entry = {
    'mode': args.mode, 'client': args.client, 'source_sha': source,
    'source_tree': git(client, 'rev-parse', 'HEAD^{tree}'),
    'coordinator_sha': coordinator_sha,
    'coordinator_tree': git(backend, 'rev-parse', 'HEAD^{tree}'),
    'contract_source_sha': git(contract_root, 'rev-parse', 'HEAD'),
    'contract_source_tree': git(contract_root, 'rev-parse', 'HEAD^{tree}'),
    'legacy_aliases': {'backend_sha': 'coordinator_sha', 'backend_tree': 'coordinator_tree', 'backend_parents': 'coordinator commit parents'},
    'backend_sha': coordinator_sha,
    'backend_tree': git(backend, 'rev-parse', 'HEAD^{tree}'),
    'backend_parents': parents(backend),
    'client_parents': parents(client),
    'pull_request_head_sha': pull_request.get('head', {}).get('sha'),
    'pull_request_base_sha': pull_request.get('base', {}).get('sha'),
    'workflow_ref': os.environ.get('GITHUB_WORKFLOW_REF'),
    'run_id': os.environ.get('GITHUB_RUN_ID'), 'job': os.environ.get('GITHUB_JOB'),
    'event_sha': os.environ.get('GITHUB_SHA'),
    'input_sha256': {p.relative_to(client).as_posix(): digest(p) for p in files},
    'actual_test_evidence': reports,
    'source_tree_scope': 'Original client Git tree before the explicitly hashed backend configuration/OpenAPI overlay',
    'run_url': f"https://github.com/{os.environ.get('GITHUB_REPOSITORY', '')}/actions/runs/{os.environ.get('GITHUB_RUN_ID', '')}",
    'inventory_sha256': digest(backend / 'infra/ci/test-inventory.json'),
    'capability_boundary': 'Frozen desktop source includes HTTP adapters; only the actual recorded test modes are verified. Model qualification and interactive UI/device acceptance remain separate.'
}
output = backend / '.tmp/ci-provenance'
output.mkdir(parents=True, exist_ok=True)
(output / (args.client + '.json')).write_text(json.dumps(entry, indent=2) + '\n')
print(json.dumps(entry, indent=2))
