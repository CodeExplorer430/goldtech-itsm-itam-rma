"""Package measured test-artifact provenance; never handle private signing keys."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
p = argparse.ArgumentParser()
p.add_argument('platform', choices=['windows', 'android'])
p.add_argument('artifact', type=Path)
p.add_argument('signature', type=Path)
a = p.parse_args()
root = Path(__file__).resolve().parents[1]
client = 'desktop' if a.platform == 'windows' else 'mobile'
proof = json.loads(a.signature.read_text())
if a.platform == 'windows' and proof['status'] != 'NotSigned':
    raise SystemExit('Expected unsigned academic Windows artifact')
if a.platform == 'android' and (proof['status'] != 'test-signed' or proof['min_sdk'] != 24):
    raise SystemExit('Android test signature or minimum SDK differs from pilot contract')
provenance = json.loads((root / '.tmp/ci-provenance' / (client + '.json')).read_text())
evidence = provenance.get('actual_test_evidence', [])
required = {'desktop-unit', 'automated-windows-smoke'} if a.platform == 'windows' else {'mobile'}
if not required.issubset({row['kind'] for row in evidence}):
    raise SystemExit('Artifact is missing actual verified execution evidence')
if any(row.get('executed', row.get('passed_checks', 0)) <= 0 for row in evidence):
    raise SystemExit('Artifact evidence contains no executed checks')
output = root / '.tmp/pilot-artifacts'
output.mkdir(parents=True, exist_ok=True)
artifact = output / a.artifact.name
if artifact.resolve() != a.artifact.resolve(): shutil.copyfile(a.artifact, artifact)
sha = hashlib.sha256(artifact.read_bytes()).hexdigest()
entry = {
    'classification': 'academic-test-artifact', 'production_release': False,
    'platform': a.platform, 'architecture': 'x64' if a.platform == 'windows' else 'arm64-v8a',
    'minimum_platform': 'Windows 11 24H2 x64' if a.platform == 'windows' else 'Android 7 / API 24',
    'artifact': artifact.name, 'bytes': artifact.stat().st_size, 'sha256': sha,
    'signature': proof, 'source': provenance,
    'integration_findings': ['PR2 client QR fallback identity requires correction before operational acceptance.'] if a.platform == 'android' else [],
    'run_url': f"https://github.com/{os.environ.get('GITHUB_REPOSITORY', '')}/actions/runs/{os.environ.get('GITHUB_RUN_ID', '')}",
    'acceptance_boundary': 'Build/test artifact only; interactive Windows and Android device acceptance remain unverified. Backend compatibility is recorded separately in frozen composed integration runs; no model qualification is implied.'
}
(output / (artifact.name + '.provenance.json')).write_text(json.dumps(entry, indent=2) + '\n')
(output / 'SHA256SUMS').write_text(sha + '  ' + artifact.name + '\n')
print(json.dumps(entry, indent=2))
