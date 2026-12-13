"""Run real desktop/API integration; synthetic inference is never model-quality evidence."""
import argparse
import importlib.util
import json
import os
from pathlib import Path
import secrets
import shutil
import ssl
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request
from ci_safety import validate_test_database

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('client', type=Path)
parser.add_argument('--backend', type=Path, help='Explicit frozen backend checkout; never substitutes the event tree')
parser.add_argument('--api-port', type=int, default=17443)
parser.add_argument('--model-port', type=int, default=11435)
args = parser.parse_args()
for port in [args.api_port, args.model_port]:
    if not 1024 <= port <= 65535:
        parser.error('Use an unprivileged integration port')
    with socket.socket() as probe:
        try: probe.bind(('127.0.0.1', port))
        except OSError: parser.error('Integration port already occupied')
client = args.client.resolve()
backend = (args.backend or root).resolve()
project = client / 'apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj'
if not project.is_file():
    raise SystemExit('Desktop candidate project missing')
validate_test_database(os.environ.get('ConnectionStrings__Database', ''))
contract = json.loads((backend / 'docs/api/openapi-v1.json').read_text())
composed = all(path in contract['paths'] for path in ['/api/v1/assets', '/api/v1/product-service-cases', '/api/v1/ai/document-drafts'])
if args.backend and not composed:
    raise SystemExit('Explicit composed backend lacks required module contracts')
source = subprocess.check_output(['git', '-C', str(backend), 'rev-parse', 'HEAD'], text=True).strip()
if args.backend:
    pin = json.loads((root / 'infra/ci/candidates.json').read_text())['backend']['sha']
    if source != pin:
        raise SystemExit('Backend checkout differs from explicit frozen candidate')
inventories = json.loads((root / 'infra/ci/test-inventory.json').read_text())
names = inventories['desktop-integration']
if not composed:
    names = [n for n in names if n.startswith('Goldtech.Desktop.Core.Tests.IntegrationTests.')]
if not names:
    raise SystemExit('Reviewed integration inventory missing')

def run(command, **kwargs):
    subprocess.run(command, check=True, **kwargs)

for name in ['global.json', 'Directory.Build.props', 'docs/api/openapi-v1.json']:
    destination = client / name
    destination.parent.mkdir(parents=True, exist_ok=True)
    if (backend / name).resolve() != destination.resolve():
        shutil.copyfile(backend / name, destination)
run(['dotnet', 'restore', str(backend / 'src/Goldtech.Api/Goldtech.Api.csproj'), '--locked-mode'])
run(['dotnet', 'build', str(backend / 'src/Goldtech.Api/Goldtech.Api.csproj'), '-c', 'Release', '--no-restore'])
api = backend / 'src/Goldtech.Api/bin/Release/net10.0/Goldtech.Api.dll'
run(['dotnet', str(api), '--migrate'])
password = 'Synthetic!' + secrets.token_hex(24)
accounts = [('it-technician', 'Technician'), ('it-requester', 'Requester'), ('it-supervisor', 'Supervisor')]
if composed:
    accounts += [('it-technician2', 'Technician'), ('it-assetadmin', 'AssetAdmin'), ('it-servicestaff', 'ServiceStaff')]
for username, role in accounts:
    run(['dotnet', str(api), '--provision'], env={**os.environ, 'GOLDTECH_PILOT_USERNAME': username,
        'GOLDTECH_PILOT_PASSWORD': password, 'GOLDTECH_PILOT_ROLE': role}, stdout=subprocess.DEVNULL)
with tempfile.TemporaryDirectory(prefix='goldtech-desktop-ci-') as scratch:
    key, cert = Path(scratch) / 'key.pem', Path(scratch) / 'cert.pem'
    run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', str(key), '-out', str(cert),
         '-days', '1', '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost,IP:127.0.0.1'],
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    model = None
    process = None
    try:
        environment = {**os.environ, 'ASPNETCORE_Kestrel__Certificates__Default__Path': str(cert),
            'ASPNETCORE_Kestrel__Certificates__Default__KeyPath': str(key),
            # 48 sequential integration tests share three fixture accounts over a few seconds; keep login limiter real.
            'RateLimits__AnonymousPerMinute': '2000',
            'RateLimits__AuthenticatedUserPerMinute': '2000',
            'RateLimits__AiPerUserPerMinute': '200',
            'RateLimits__ReportsPerUserPerMinute': '200',
            'RateLimits__GlobalAuthenticatedPerMinute': '4000'}
        if composed:
            fake = client / 'apps/desktop/tools/fake-ollama.py'
            if not fake.is_file():
                raise RuntimeError('Frozen client synthetic model helper missing')
            model = subprocess.Popen([sys.executable, str(fake), '--port', str(args.model_port)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            environment.update({'Ai__OllamaUrl': f'http://127.0.0.1:{args.model_port}', 'Ai__Model': 'synthetic-ci-only'})
        process = subprocess.Popen(['dotnet', str(api), '--urls', f'https://localhost:{args.api_port}'], env=environment,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        context = ssl.create_default_context(cafile=str(cert))
        for attempt in range(60):
            try:
                with urllib.request.urlopen(f'https://localhost:{args.api_port}/health/ready', context=context, timeout=1) as response:
                    if response.status == 200:
                        break
            except (OSError, urllib.error.URLError):
                if process.poll() is not None or (model and model.poll() is not None):
                    raise RuntimeError('Owned backend/model process exited before readiness')
                time.sleep(.25)
        else:
            raise RuntimeError('Backend failed readiness')
        reports = client / '.tmp/desktop-integration'
        if reports.exists():
            shutil.rmtree(reports)  # Only the dedicated generated evidence directory.
        run(['dotnet', 'restore', str(project), '--locked-mode'])
        run(['dotnet', 'test', str(project), '-c', 'Release', '--no-restore', '--filter', 'Kind=Integration',
             '--logger', 'trx;LogFileName=integration.trx', '--results-directory', str(reports),
             '--', 'xUnit.ParallelizeTestCollections=false'],
            env={**os.environ, 'GOLDTECH_API_URL': f'https://localhost:{args.api_port}/', 'GOLDTECH_IT_COMPOSED': '1' if composed else '0',
                 'GOLDTECH_IT_PASSWORD': password, 'GOLDTECH_IT_TLS_CERT': str(cert), 'GOLDTECH_IT_SLOW': '1' if composed else '0'})
        spec = importlib.util.spec_from_file_location('check_trx', root / 'scripts/check-trx.py')
        checker = importlib.util.module_from_spec(spec); spec.loader.exec_module(checker)
        count = checker.verify(reports / 'integration.trx', expected=len(names), inventory=names)
        import hashlib
        digest = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
        evidence = {'backend_source_sha': source, 'backend_source_tree': subprocess.check_output(['git', '-C', str(backend), 'rev-parse', 'HEAD^{tree}'], text=True).strip(),
            'schema_digest': digest(backend / 'docs/api/openapi-v1.json'), 'api_binary_digest': digest(api),
            'composed': composed, 'model_kind': 'synthetic-test-double' if composed else 'not-used', 'slow_timeout_scenario_enabled': composed,
            'runner_parallelize_test_collections': False,
            'actual_tests_passed': count, 'failed': 0, 'skipped': 0,
            'boundary': 'Real client HTTP adapters and API/database; synthetic model only; no model qualification or interactive UI acceptance'}
        (reports / 'backend-source.json').write_text(json.dumps(evidence, indent=2) + '\n')
        print(f'PASS desktop/API integration: {count} exact reviewed scenarios; zero failed/skipped; model is synthetic.')
    finally:
        for owned in [process, model]:
            if owned:
                owned.terminate()
                try: owned.wait(timeout=10)
                except subprocess.TimeoutExpired: owned.kill(); owned.wait()
