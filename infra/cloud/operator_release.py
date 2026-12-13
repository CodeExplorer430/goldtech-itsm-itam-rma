"""Reviewed workstation release for the explicitly approved Neon and Render staging targets."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import urllib.error

from infra.cloud import durable_database as db
from infra.cloud import populated_backup as _backup
from infra.cloud.durable_evidence import Ledger, private_directory, private_file, require_bindings
from infra.cloud.migration_artifact import fresh, verify_disposable
from infra.cloud.operator_preflight import BASE, TARGET, preflight
from infra.cloud.populated_preflight import validate_owner_issue_approval
from infra.cloud.populated_recovery import _github_paginated
from infra.cloud.registry_release import verify_image
from infra.cloud.release import request, verify_main
from infra.cloud.render_release import NAME, Render, Smoke

ROOT = Path(__file__).resolve().parents[2]
OWNER = 'CodeExplorer430'
QA_USERS = ('render-qa-01@goldtech.example', 'render-qa-02@goldtech.example')


def now():
    return datetime.now(timezone.utc).isoformat()


def check_source(sha):
    git = lambda *args: db.ops.run(['git', '-C', str(ROOT), *args], 'Check clean release checkout').decode().strip()
    if git('rev-parse', 'HEAD') != sha or git('status', '--porcelain', '--untracked-files=all'):
        raise ValueError('Run from a clean checkout of the approved release commit')


def report_digest(path):
    with private_file(path) as file:
        return hashlib.file_digest(file, 'sha256').hexdigest()


def approved_review(args, ledger, binding, qa):
    if type(args.approval_comment) is not int or args.approval_comment < 1:
        raise ValueError('Provide the project-owner security review comment from coordination issue #43')
    file_hashes = {name: report_digest(ledger.directory / name) for name in
                   ('image-scan.json', 'dependency-scan.json')}
    gh_token = os.environ['GH_TOKEN']
    comment = request(f'{BASE}/issues/comments/{args.approval_comment}', gh_token)
    comments, comments_complete = _github_paginated(f'{BASE}/issues/43/comments', gh_token)
    expected = [
        'Goldtech durable synthetic staging approved',
        binding['source_sha'], binding['image'], TARGET, binding['workspace'], qa['service_id'],
        qa['deploy_id'], file_hashes['image-scan.json'], file_hashes['dependency-scan.json'],
    ]
    validate_owner_issue_approval(
        comment, expected, comments, comments_complete,
        issue_url=BASE + '/issues/43', owner=OWNER, label='security',
    )
    return file_hashes


def validate_scan(data, name, image=None):
    report = json.loads(data)
    if (not isinstance(report, dict) or report.get('SchemaVersion') != 2
            or not isinstance(report.get('Results'), list) or not report['Results']):
        raise ValueError(f'{name} has no valid Trivy results')
    if image is not None:
        metadata = report.get('Metadata')
        digests = metadata.get('RepoDigests') if isinstance(metadata, dict) else None
        if not isinstance(digests, list) or image not in digests:
            raise ValueError('Final image scan does not identify the approved registry image')
    for group in report['Results']:
        if (not isinstance(group, dict) or not isinstance(group.get('Target'), str)
                or not group['Target'] or not isinstance(group.get('Secrets', []), list)
                or not isinstance(group.get('Vulnerabilities', []), list)):
            raise ValueError(f'{name} has malformed Trivy findings')
        if group.get('Secrets'):
            raise ValueError(f'{name} has a release-blocking secret finding')
        for item in group.get('Vulnerabilities', []):
            if not isinstance(item, dict) or item.get('Severity') not in ('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL'):
                raise ValueError(f'{name} has a malformed vulnerability finding')
            if item['Severity'] in ('CRITICAL', 'HIGH'):
                raise ValueError(f'{name} has a release-blocking vulnerability')


def make_reports(args, ledger):
    db.ops.run(['trivy', 'image', '--download-db-only'], 'Refresh Trivy vulnerability database')
    commands = {
        'image-scan.json': ['image', '--scanners', 'vuln,secret', args.image],
        'dependency-scan.json': ['fs', '--scanners', 'vuln,secret', '--include-dev-deps', str(ROOT)],
    }
    for name, command in commands.items():
        mode, *options = command
        data = db.ops.run(['trivy', mode, '--format', 'json', *options], f'Produce {name}', timeout=900)
        with (ledger.directory / name).open('wb') as file:
            file.write(data)
        validate_scan(data, name, image=args.image if mode == 'image' else None)
    ledger.write('scans', dict(image=args.image, created_at=now(),
                               version=db.ops.run(['trivy', '--version'], 'Scanner version').decode(),
                               reports={name: report_digest(ledger.directory / name) for name in commands}))


def assert_scans(args, ledger):
    scans = ledger.read('scans')
    fresh(scans['created_at'], datetime.now(timezone.utc))
    require_bindings(scans, {'image': args.image})
    for name in ('image-scan.json', 'dependency-scan.json'):
        if report_digest(ledger.directory / name) != scans['reports'][name]:
            raise ValueError('Security report changed after scanning')


def qa_accounts(directory):
    return {name: db.local_password(directory / f'qa-account-{i}') + 'Aa!'
            for i, name in enumerate(QA_USERS, 1)}


def prepare_qa(args, ledger, binding, render):
    target = db.qa_target(args.qa_branch)
    owner, marker = db.connect(target)
    runtime = db.runtime_config(owner, db.local_password(ledger.directory / 'qa-runtime'))
    try:
        checkpoint = ledger.read('qa-database')
        require_bindings(checkpoint, binding | {'qa_target': target})
    except FileNotFoundError:
        db.assert_empty(owner)
        ledger.write('qa-database', binding | {'qa_target': target})
    if db.ops.sql(owner, "SELECT to_regnamespace('goldtech_operations') IS NOT NULL") == 'f':
        db.assert_empty(owner)
        db.initialize(owner, runtime, marker)
    db.assert_marker(runtime, marker)
    db.migrate(args.image, owner)
    db.assert_runtime(runtime, marker)
    accounts = qa_accounts(ledger.directory)
    users = db.ops.sql(owner, 'SELECT lower("UserName") FROM public."AspNetUsers";').splitlines()
    if not set(users) <= set(accounts):
        raise ValueError('QA branch contains other user records')
    for name, password in accounts.items():
        if name not in users:
            env = db.ops.pg_env({}) | dict(ConnectionStrings__Database=db.connection_string(owner),
                GOLDTECH_PILOT_USERNAME=name, GOLDTECH_PILOT_PASSWORD=password, GOLDTECH_PILOT_ROLE='Requester')
            db.ops.run(['docker', 'run', '--rm', '--entrypoint', 'dotnet',
                        '-e', 'ConnectionStrings__Database', '-e', 'GOLDTECH_PILOT_USERNAME',
                        '-e', 'GOLDTECH_PILOT_PASSWORD', '-e', 'GOLDTECH_PILOT_ROLE',
                        args.image, 'Goldtech.Api.dll', '--provision'], 'Provision isolated QA account', env=env)
    service, origin = render.create_or_find(args.image, args.registry_credential)
    service_id = service['id']
    settings = render.settings(origin, db.connection_string(runtime))
    existing = render.environment(service_id)
    if existing and existing != settings:
        raise ValueError('Render service has another release environment')
    try:
        deploy_id = render.deploy(service_id, args.image, settings, ledger, 'qa')
        smoke = Smoke(origin)
        smoke.edge()
        smoke.authenticate(accounts, qa=True)
        smoke.rate_limit()
        render.set_suspended(service_id, True)
        smoke.call('/health/ready', {403, 404, 410, 503})
        render.set_suspended(service_id, False)
        render.assert_live(service_id, deploy_id, args.image, settings)
        smoke.wait_ready()
    except Exception:
        render.set_suspended(service_id, True)
        raise
    result = binding | dict(service_id=service_id, origin=origin, deploy_id=deploy_id, qa_target=target,
                            rollback_exercised=True, created_at=now())
    ledger.write('qa', result)
    return result


def check_qa(args, ledger, binding, render):
    qa = ledger.read('qa')
    require_bindings(qa, binding | {'rollback_exercised': True})
    fresh(qa['created_at'], datetime.now(timezone.utc))
    _, origin = render.service(qa['service_id'])
    require_bindings(qa, {'origin': origin})
    target = db.qa_target(qa['qa_target'].split('/')[1])
    require_bindings(qa, {'qa_target': target})
    return qa


def backup(owner, ledger, key, stage):
    name = f'{stage}-{secrets.token_hex(8)}.dump.gpg'
    digest = db.ops.backup_restore(owner, ledger.directory / name, key, verify_data=True)
    return dict(name=name, sha256=digest)


def confirm_backups(ledger, backups):
    for label in ('pre', 'post'):
        record = backups[label]
        if not re.fullmatch(label + r'-[a-f0-9]{16}\.dump\.gpg', record['name']):
            raise ValueError('Invalid release archive name')
        ledger.verify_archive(record['name'], record['sha256'])


def run_durable(args, ledger, binding, qa, owner, runtime, marker):
    if not getattr(args, 'recovery_key', None):
        raise ValueError('Supply --recovery-key outside the release ledger directory for durable backups')
    recovery_key = Path(args.recovery_key)
    _backup.load_separate_recovery_key(ledger.directory / 'pre-validation.dump.gpg', recovery_key)
    expected = binding | dict(service_id=qa['service_id'], qa_deploy_id=qa['deploy_id'])
    try:
        checkpoint = ledger.read('durable-start')
        require_bindings(checkpoint, expected)
        pre = checkpoint['pre']
        ledger.verify_archive(pre['name'], pre['sha256'])
    except FileNotFoundError as error:
        if error.filename != str(ledger.directory / 'durable-start.json'):
            raise
        db.assert_empty(owner)
        pre = backup(owner, ledger, recovery_key, 'pre')
        ledger.write('durable-start', expected | {'pre': pre})
    verify_main(args.sha, os.environ['GH_TOKEN'])
    if db.ops.sql(owner, "SELECT to_regnamespace('goldtech_operations') IS NOT NULL") == 'f':
        db.assert_empty(owner)
        db.initialize(owner, runtime, marker)
    db.assert_marker(runtime, marker)
    existing = db.ops.sql(owner, db.ops.HISTORY + ';').splitlines() if db.ops.manifest_exists(owner) else []
    valid = sorted(path.stem for path in (ROOT / 'src/Goldtech.Api/Data/Migrations').glob('20*.cs')
                   if '.Designer.' not in path.name)
    db.ops.require(existing == valid[:len(existing)], 'Unexpected durable migration checkpoint')
    db.migrate(args.image, owner)
    migrations = db.assert_runtime(runtime, marker)
    seeds = db.seed_twice(args.image, TARGET, owner, runtime, ledger.directory / 'seed-accounts.json')
    post = backup(owner, ledger, recovery_key, 'post')
    result = expected | dict(created_at=now(), backups=dict(pre=pre, post=post),
                             migrations=migrations, seed_runs=seeds)
    ledger.write('durable', result)
    return result


def verify_durable(ledger, binding, qa, owner, runtime, marker):
    evidence = ledger.read('durable')
    require_bindings(evidence, binding | dict(service_id=qa['service_id'], qa_deploy_id=qa['deploy_id']))
    fresh(evidence['created_at'], datetime.now(timezone.utc))
    confirm_backups(ledger, evidence['backups'])
    inventory = db.inventory(owner)
    require_bindings(evidence, dict(migrations=db.assert_runtime(runtime, marker), seed_runs=[inventory, inventory]))
    return evidence


def rollback(ledger, workspace, render):
    qa = ledger.read('qa')
    require_bindings(qa, {'workspace': workspace, 'target': TARGET, 'rollback_exercised': True})
    service_id = qa['service_id']
    _, origin = render.service(service_id)
    require_bindings(qa, {'origin': origin})
    render.set_suspended(service_id, True)
    ledger.write('rollback', dict(service_id=service_id, performed_at=now(), state='suspended'))
    return dict(service_id=service_id, state='suspended')


def execute(args, ledger):
    workspace = os.environ['GOLDTECH_RENDER_WORKSPACE']
    if args.command == 'rollback':
        return rollback(ledger, workspace, Render(workspace))
    check_source(args.sha)
    preflight(args.sha, os.environ['GH_TOKEN'])
    rehearsal = verify_disposable(args.rehearsal_run, args.sha)
    if rehearsal['migration_ids'] != sorted(path.stem for path in
            (ROOT / 'src/Goldtech.Api/Data/Migrations').glob('20*.cs') if '.Designer.' not in path.name):
        raise ValueError('Rehearsal migration inventory differs from this checkout')
    config_digest = verify_image(args.image, args.sha)
    if config_digest != args.built_config:
        raise ValueError('Registry config differs from the locally built candidate')
    binding = dict(target=TARGET, workspace=workspace, source_sha=args.sha, image=args.image,
                   config_digest=config_digest, rehearsal_run=args.rehearsal_run,
                   rehearsal_backup=rehearsal['backup_sha256'])
    if args.command == 'qa':
        make_reports(args, ledger)
        return prepare_qa(args, ledger, binding, Render(workspace))
    render = Render(workspace)
    qa = check_qa(args, ledger, binding, render)
    assert_scans(args, ledger)
    reports = approved_review(args, ledger, binding, qa)
    binding |= dict(approval_comment=args.approval_comment, security_reports=reports)
    owner, marker = db.connect(TARGET)
    with db.lock(owner):
        return operate_durable(args, ledger, binding, qa, render, owner, marker)


def operate_durable(args, ledger, binding, qa, render, owner, marker):
    runtime_secret = ledger.directory / 'durable-runtime'
    if args.command == 'migrate':
        qa_owner, _ = db.connect(qa['qa_target'])
        qa_runtime = db.runtime_config(qa_owner, db.local_password(ledger.directory / 'qa-runtime'))
        render.assert_live(qa['service_id'], qa['deploy_id'], args.image,
                           render.settings(qa['origin'], db.connection_string(qa_runtime)))
        runtime = db.runtime_config(owner, db.local_password(runtime_secret))
        if (ledger.directory / 'durable.json').exists():
            return verify_durable(ledger, binding, qa, owner, runtime, marker)
        return run_durable(args, ledger, binding, qa, owner, runtime, marker)
    with private_file(runtime_secret) as file:
        runtime = db.runtime_config(owner, file.read().decode())
    evidence = verify_durable(ledger, binding, qa, owner, runtime, marker)
    if args.command == 'verify':
        return evidence
    service_id, origin = qa['service_id'], qa['origin']
    settings = render.settings(origin, db.connection_string(runtime))
    with private_file(ledger.directory / 'seed-accounts.json') as file:
        accounts = json.load(file)
    require_bindings(accounts, {'target': TARGET})
    smoke_accounts = {name: accounts['accounts'][name] for name in ('sales-01@goldtech.example', 'sales-02@goldtech.example')}
    preflight(args.sha, os.environ['GH_TOKEN'])
    if not (ledger.directory / 'durable-operation.json').exists():
        qa_owner, _ = db.connect(qa['qa_target'])
        with private_file(ledger.directory / 'qa-runtime') as file:
            qa_runtime = db.runtime_config(qa_owner, file.read().decode())
        render.assert_live(service_id, qa['deploy_id'], args.image,
                           render.settings(origin, db.connection_string(qa_runtime)))
    try:
        deploy_id = render.deploy(service_id, args.image, settings, ledger, 'durable')
        smoke = Smoke(origin)
        smoke.edge()
        smoke.authenticate(smoke_accounts)
        smoke.ready()
    except Exception:
        rollback(ledger, render.workspace, render)
        raise
    result = binding | dict(service_id=service_id, deployment_id=deploy_id, origin=origin, deployed_at=now())
    ledger.write('deployed', result)
    return result


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=['qa', 'migrate', 'verify', 'deploy', 'rollback'])
    parser.add_argument('--state-root', required=True, type=Path)
    parser.add_argument('--release', required=True, help='Name of a dedicated mode 0700 directory under state-root')
    parser.add_argument('--key', required=True, type=Path)
    parser.add_argument('--sha')
    parser.add_argument('--image')
    parser.add_argument('--built-config', help='Docker image config ID recorded before publishing')
    parser.add_argument('--rehearsal-run', type=int)
    parser.add_argument('--qa-branch')
    parser.add_argument('--registry-credential', default='')
    parser.add_argument('--approval-comment', type=int)
    parser.add_argument('--recovery-key', type=Path, help='Separate mode 0600 recovery key outside state-root')
    args = parser.parse_args()
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,80}', args.release):
        parser.error('Invalid local release directory name')
    if args.command != 'rollback' and not (args.sha and args.image and args.built_config and args.rehearsal_run):
        parser.error('Supply --sha, --image, --built-config, and --rehearsal-run')
    if args.command == 'migrate' and not args.recovery_key:
        parser.error('Supply --recovery-key outside the release directory for migrate')
    try:
        root = private_directory(args.state_root)
        ledger = Ledger(root / args.release, args.key)
        if ledger.directory.resolve().is_relative_to(ROOT):
            raise ValueError('Keep durable credentials and evidence outside the repository')
        with ledger.lock():
            print(json.dumps(execute(args, ledger), sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError, RuntimeError) as error:
        details = f' HTTP {error.code}' if isinstance(error, urllib.error.HTTPError) else ''
        diagnosis = f' {error}' if type(error) in (ValueError, RuntimeError) else ''
        print(f'{NAME} {args.command} stopped ({type(error).__name__}{details}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
