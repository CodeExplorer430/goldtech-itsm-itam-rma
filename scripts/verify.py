#!/usr/bin/env python3
"""Fail-fast check runner. --scope bootstrap is not equivalent to a full build."""
from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REQUIRED = [
    'README.md', 'AGENTS.md', 'CLAUDE.md', 'GEMINI.md',
    'docs/engineering/constitution.md', 'docs/architecture/platform-ownership.md',
    'docs/ai/ai-documentation-assistant.md', 'docs/security/threat-model.md',
    'specs/000-foundation/spec.md', 'specs/000-foundation/plan.md',
    'specs/000-foundation/tasks.md', 'src/Goldtech.Api/Program.cs',
    'src/Goldtech.Api/Goldtech.Api.csproj', 'apps/web/package.json',
    'apps/web/src/App.tsx', 'apps/desktop/Goldtech.Desktop/App.xaml',
    'apps/mobile/pubspec.yaml', 'apps/mobile/lib/main.dart',
    'tests/ai/evaluation-cases.json', '.github/workflows/bootstrap.yml',
    'tests/seed/test_staging_seed.py',
]
FORBIDDEN_NAMES = {'id_rsa', 'id_ed25519', 'service-account.json', '.env', 'key.properties'}
IGNORED_BUILD_DIRS = {'TestResults', 'dist', 'node_modules', 'bin', 'obj', '.dart_tool', 'build'}


def bootstrap() -> None:
    missing = [p for p in REQUIRED if not (ROOT / p).is_file()]
    if missing:
        raise RuntimeError('Required files missing: ' + ', '.join(missing))
    for f in ROOT.rglob('*.json'):
        if any(d in f.parts for d in ('node_modules', 'bin', 'obj')):
            continue
        try:
            json.loads(f.read_text(encoding='utf-8'))
        except (ValueError, UnicodeDecodeError) as exc:
            raise RuntimeError(f'Invalid JSON in {f.relative_to(ROOT)}: {exc}') from exc
    for f in [*ROOT.rglob('*.csproj'), *ROOT.rglob('*.xaml'), ROOT / 'Directory.Build.props']:
        ET.parse(f)
    for f in ROOT.rglob('*'):
        if not f.is_file():
            continue
        if any(d in f.relative_to(ROOT).parts[:-1] for d in IGNORED_BUILD_DIRS):
            continue
        if f.name in FORBIDDEN_NAMES or f.suffix.lower() in {'.pfx', '.p12', '.jks'}:
            raise RuntimeError(f'Forbidden secret-bearing file name: {f.relative_to(ROOT)}')
        if f.suffix.lower() in {'.zip', '.7z', '.rar'}:
            raise RuntimeError(f'No source/reference archives should be committed: {f.relative_to(ROOT)}')
    spec = (ROOT / 'specs/000-foundation/spec.md').read_text(encoding='utf-8')
    for keyword in ('FR-001', 'FR-010', 'asset', 'RMA'):
        if keyword not in spec:
            raise RuntimeError(f'Baseline spec lacks {keyword}')
    cases = json.loads((ROOT / 'tests/ai/evaluation-cases.json').read_text(encoding='utf-8'))
    if len(cases) < 3:
        raise RuntimeError('AI evaluation seed dataset too small')
    print('PASS bootstrap: required structure, JSON, XML, policy markers, known secret-file hygiene.')
    print('NOTE bootstrap does NOT compile code, verify credentials, run AI, or prove cross-platform flows.')


def run(command: list[str], cwd: Path = ROOT) -> None:
    if shutil.which(command[0]) is None:
        raise RuntimeError(f'Missing prerequisite CLI: {command[0]}')
    print(f'RUN in {cwd.relative_to(ROOT) or "."}: {" ".join(command)}', flush=True)
    completed = subprocess.run(command, cwd=cwd, check=False)
    if completed.returncode != 0:
        raise RuntimeError(f'Command failed with exit {completed.returncode}: {command}')


def api() -> None:
    run(['dotnet', 'restore', 'tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj', '--locked-mode'])
    run(['dotnet', 'build', 'tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj', '-c', 'Release', '--no-restore'])
    if not os.environ.get('ConnectionStrings__Database'):
        raise RuntimeError('API integration gate requires ConnectionStrings__Database for an isolated PostgreSQL database.')
    run(['dotnet', 'test', 'tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj', '-c', 'Release', '--no-build', '--no-restore'])


def web() -> None:
    if not (ROOT / 'apps/web/package-lock.json').exists():
        raise RuntimeError('No npm lockfile; run npm install once, review and commit package-lock.json before npm ci.')
    run(['npm', 'ci', '--no-audit', '--no-fund'], ROOT / 'apps/web')
    run(['npm', 'run', 'check'], ROOT / 'apps/web')


def landing() -> None:
    if not (ROOT / 'apps/landing/package-lock.json').exists():
        raise RuntimeError('No npm lockfile for apps/landing; run npm install once, review and commit package-lock.json before npm ci.')
    run(['npm', 'ci', '--no-audit', '--no-fund'], ROOT / 'apps/landing')
    run(['npm', 'run', 'check'], ROOT / 'apps/landing')
    run(['npm', 'test'], ROOT / 'apps/landing')


def mobile() -> None:
    if not (ROOT / 'apps/mobile/android').is_dir():
        raise RuntimeError('Flutter Android host missing; generate with flutter create --platforms=android .')
    run(['flutter', 'pub', 'get'], ROOT / 'apps/mobile')
    run(['flutter', 'analyze'], ROOT / 'apps/mobile')
    run(['flutter', 'test'], ROOT / 'apps/mobile')


def desktop() -> None:
    if sys.platform != 'win32':
        raise RuntimeError('Native Windows required for desktop gate; Linux cross-target build is not UI validation.')
    run(['dotnet', 'build', 'apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj', '-c', 'Release'])


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument('--scope', choices=('bootstrap', 'api', 'web', 'landing', 'mobile', 'desktop', 'all'), default='bootstrap')
    args = parser.parse_args()
    try:
        bootstrap()
        selected = ['api', 'web', 'landing', 'mobile', 'desktop'] if args.scope == 'all' else ([] if args.scope == 'bootstrap' else [args.scope])
        for name in selected:
            globals()[name]()
    except (RuntimeError, ET.ParseError) as error:
        print(f'FAIL {args.scope}: {error}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
