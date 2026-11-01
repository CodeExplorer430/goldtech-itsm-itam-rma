"""Run real desktop/API integration with isolated PostgreSQL and temporary TLS."""
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request
import ssl

root = Path(__file__).resolve().parents[1]
client = Path(sys.argv[1]).resolve()
project = client / 'apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj'
if not project.is_file():
    raise SystemExit('Desktop candidate project missing')
if '_test' not in os.environ.get('ConnectionStrings__Database', ''):
    raise SystemExit('Isolated test database connection required')

def run(args, **kwargs):
    subprocess.run(args, check=True, **kwargs)

run(['dotnet', 'restore', str(root / 'src/Goldtech.Api/Goldtech.Api.csproj'), '--locked-mode'])
run(['dotnet', 'build', str(root / 'src/Goldtech.Api/Goldtech.Api.csproj'), '-c', 'Release', '--no-restore'])
api = root / 'src/Goldtech.Api/bin/Release/net10.0/Goldtech.Api.dll'
run(['dotnet', str(api), '--migrate'])
password = 'Synthetic!' + secrets.token_hex(24)
for username, role in [('it-technician', 'Technician'), ('it-requester', 'Requester'), ('it-supervisor', 'Supervisor')]:
    run(['dotnet', str(api), '--provision'], env={**os.environ, 'GOLDTECH_PILOT_USERNAME': username,
        'GOLDTECH_PILOT_PASSWORD': password, 'GOLDTECH_PILOT_ROLE': role}, stdout=subprocess.DEVNULL)
with tempfile.TemporaryDirectory(prefix='goldtech-desktop-ci-') as scratch:
    key, cert = Path(scratch) / 'key.pem', Path(scratch) / 'cert.pem'
    run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-keyout', str(key), '-out', str(cert),
         '-days', '1', '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost,IP:127.0.0.1'],
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    process = subprocess.Popen(['dotnet', str(api), '--urls', 'https://localhost:17443'], env={**os.environ,
        'ASPNETCORE_Kestrel__Certificates__Default__Path': str(cert),
        'ASPNETCORE_Kestrel__Certificates__Default__KeyPath': str(key)}, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        context = ssl.create_default_context(cafile=str(cert))
        for attempt in range(60):
            try:
                with urllib.request.urlopen('https://localhost:17443/health/ready', context=context, timeout=1) as response:
                    if response.status == 200:
                        break
            except (OSError, urllib.error.URLError):
                if process.poll() is not None:
                    raise RuntimeError('Backend exited before readiness')
                time.sleep(.25)
        else:
            raise RuntimeError('Backend failed readiness')
        reports = client / '.tmp/desktop-integration'
        if reports.exists():
            shutil.rmtree(reports)  # Dedicated evidence directory only, never a database or client source.
        run(['dotnet', 'restore', str(project), '-p:RestorePackagesWithLockFile=false'])
        run(['dotnet', 'test', str(project), '-c', 'Release', '--no-restore', '--filter', 'Kind=Integration',
             '--logger', 'trx;LogFileName=integration.trx', '--results-directory', str(reports)],
            env={**os.environ, 'GOLDTECH_API_URL': 'https://localhost:17443/',
                 'GOLDTECH_IT_PASSWORD': password, 'GOLDTECH_IT_TLS_CERT': str(cert)})
        run([sys.executable, str(root / 'scripts/check-trx.py'), str(reports / 'integration.trx')])
    finally:
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
