"""Package academic artifacts and bind them to actual main execution evidence."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[1]
MIN_WINDOWS_RUNTIME_PATCH = 15
WINDOWS_DEPS = 'Goldtech.Desktop.deps.json'
WINDOWS_RUNTIME = 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/'


def windows_proof(artifact, signature):
    proof = json.loads(signature.read_text(encoding='utf-8-sig'))
    if proof['status'] != 'NotSigned':
        raise SystemExit('Expected unsigned academic Windows artifact')
    with ZipFile(artifact) as archive:
        if 'Goldtech.Desktop.exe' not in archive.namelist() or 'coreclr.dll' not in archive.namelist():
            raise SystemExit('Expected self-contained Windows application')
        libraries = json.loads(archive.read(WINDOWS_DEPS))['libraries']
    versions = [key.removeprefix(WINDOWS_RUNTIME) for key in libraries if key.startswith(WINDOWS_RUNTIME)]
    if len(versions) != 1 or not re.fullmatch(r'10\.0\.\d+', versions[0]):
        raise SystemExit('Expected a single supported Windows .NET 10 runtime pack')
    if int(versions[0].split('.')[-1]) < MIN_WINDOWS_RUNTIME_PATCH:
        raise SystemExit('Published Windows runtime does not meet the security patch floor')
    return {**proof, 'runtime_pack': versions[0]}


def android_proof(artifact, signature):
    report = signature.read_text()
    min_sdk = int(signature.with_name('android-min-sdk.txt').read_text().strip())
    has_internet = 'android.permission.INTERNET' in signature.with_name('android-permissions.txt').read_text().splitlines()
    signer = re.findall(r'^(?:Signer #\d+|V2 Signer:) certificate SHA-256 digest: ([a-fA-F0-9]{64})\s*$', report, re.MULTILINE)
    if (min_sdk != 24 or not has_internet or len(signer) != 1
            or 'Number of signers: 1' not in report or 'CN=Android Debug' not in report
            or 'Verified using v2 scheme (APK Signature Scheme v2): true' not in report):
        raise SystemExit('Expected Android API 24, INTERNET permission and one Android Debug v2 test signature')
    with ZipFile(artifact) as archive:
        if 'lib/arm64-v8a/libapp.so' not in archive.namelist():
            raise SystemExit('Expected an arm64 Flutter application')
    return {
        'status': 'test-signed', 'min_sdk': min_sdk, 'internet_permission': has_internet,
        'android_debug_certificate_sha256': signer[0].lower(), 'signature_scheme': 'v2',
        'java': signature.with_name('android-java.txt').read_text().splitlines()[0],
        'flutter': '3.47.5', 'flutter_revision': '6a19cca56475dbfba1478ee68d7bd0c2ef891da1',
    }


def require_evidence(provenance, client, sha):
    if (not re.fullmatch(r'[0-9a-f]{40}', sha) or provenance['mode'] != 'event'
            or any(provenance.get(name) != sha for name in ('event_sha', 'source_sha', 'coordinator_sha', 'contract_source_sha'))):
        raise SystemExit('Artifact provenance must use only the verified main commit')
    evidence = provenance['actual_test_evidence']
    required = {'desktop-unit', 'automated-windows-smoke'} if client == 'desktop' else {'mobile'}
    if {row['kind'] for row in evidence} != required or len(evidence) != len(required):
        raise SystemExit('Artifact is missing required verified execution evidence')
    for row in evidence:
        if row.get('executed', row.get('passed_checks', 0)) <= 0 or row.get('failed', 0) or row.get('skipped', 0):
            raise SystemExit('Artifact evidence has no execution, failures or skips')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('platform', choices=['windows', 'android'])
    parser.add_argument('artifact', type=Path)
    parser.add_argument('signature', type=Path)
    args = parser.parse_args()
    if os.environ.get('GITHUB_REF') != 'refs/heads/main' or os.environ.get('GITHUB_EVENT_NAME') != 'workflow_dispatch':
        raise SystemExit('Package creation requires a main workflow dispatch')
    windows = args.platform == 'windows'
    client = 'desktop' if windows else 'mobile'
    source = json.loads((ROOT / '.tmp/ci-provenance' / (client + '.json')).read_text())
    require_evidence(source, client, os.environ.get('GITHUB_SHA', ''))
    proof = windows_proof(args.artifact, args.signature) if windows else android_proof(args.artifact, args.signature)
    output = ROOT / '.tmp/pilot-artifacts'
    output.mkdir(parents=True, exist_ok=True)
    artifact = output / args.artifact.name
    shutil.copyfile(args.artifact, artifact)
    with artifact.open('rb') as file:
        digest = hashlib.file_digest(file, 'sha256').hexdigest()
    entry = {
        'classification': 'academic-test-artifact', 'production_release': False,
        'platform': args.platform, 'architecture': 'x64' if windows else 'arm64-v8a',
        'minimum_platform': 'Windows 11 24H2 x64' if windows else 'Android 7 / API 24',
        'artifact': artifact.name, 'bytes': artifact.stat().st_size, 'sha256': digest,
        'signature': proof, 'source': source, 'run_url': source['run_url'],
        'acceptance_boundary': 'Automated package verification. Interactive and device acceptance require separate evidence.',
    }
    (output / (artifact.name + '.provenance.json')).write_text(json.dumps(entry, indent=2) + '\n')
    (output / 'SHA256SUMS').write_text(digest + '  ' + artifact.name + '\n')
    print(json.dumps(entry, indent=2))


if __name__ == '__main__':
    main()
