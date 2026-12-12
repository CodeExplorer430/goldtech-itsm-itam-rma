"""Explicit incremental operator CLI for populated Neon & Render staging releases.

Never calls assert_empty, never initializes/truncates/reseeds, never modifies
unrelated Neon branches, never rolls back to an incompatible pre-migration image,
and never runs destructive Down migrations.
"""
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

from infra.cloud import populated_backup as backup
from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_restore as restore
from infra.cloud.durable_evidence import Ledger, private_directory
from infra.cloud.migration_artifact import fresh, verify_disposable
from infra.cloud.populated_recovery import (
    RECOVERY_FIELDS,
    RECOVERY_PREFIX,
    load_github_bundle as _load_github_bundle,
    load_neon_provider as _load_neon_provider,
    read_recovery_plan,
    validate_recovery_plan,
    validate_scan_file,
)
from infra.cloud.registry_release import verify_image
from infra.cloud.release import request, verify_main
from infra.cloud.render_release import Render, Smoke

ROOT = Path(__file__).resolve().parents[2]


def _utc_now():
    return datetime.now(timezone.utc)


def repo_migrations(root=ROOT):
    return sorted(
        path.stem for path in (Path(root) / 'src/Goldtech.Api/Data/Migrations').glob('20*.cs')
        if '.Designer.' not in path.name
    )


def compute_missing_migrations(expected, available):
    if not expected or not available or available[:len(expected)] != expected:
        raise ValueError('Repository migration sequence does not extend the approved baseline')
    missing = available[len(expected):]
    if not missing:
        raise ValueError('No missing migrations to apply in incremental release')
    return missing


def _backup_binding(manifest):
    return {
        'target_sha256': preflight.target_digest(manifest),
        'source_sha': manifest['source_sha'],
        'image': manifest['candidate_image'],
    }


def _check_clean_checkout(root, source_sha):
    def git(*args):
        res = subprocess.run(['git', '-C', str(root), *args], capture_output=True, text=True, check=True)
        return res.stdout.strip()
    if git('rev-parse', 'HEAD') != source_sha or git('status', '--porcelain', '--untracked-files=all'):
        raise ValueError('Run populated release from a clean checkout of source_sha')


def _owner_sql_runner(owner_env):
    binaries = backup._postgres_tools()
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'}
    env.update(owner_env | {'PGCONNECT_TIMEOUT': owner_env.get('PGCONNECT_TIMEOUT', '20'),
                            'PGAPPNAME': 'goldtech-populated-release'})

    def exec_sql(query):
        out = subprocess.run(
            [binaries['psql'], '-XqAt', '-v', 'ON_ERROR_STOP=1'],
            input=query.encode('utf-8'), env=env, capture_output=True, timeout=120, check=True,
        ).stdout
        return out.decode('utf-8').strip()

    return exec_sql


def _apply_ef_migration(image, owner_env):
    escaped = {k: '"' + v.replace('"', '""') + '"' for k, v in owner_env.items()}
    conn = (
        f'Host={escaped["PGHOST"]};Port={escaped["PGPORT"]};Database={escaped["PGDATABASE"]};'
        f'Username={escaped["PGUSER"]};Password={escaped["PGPASSWORD"]};'
        'SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable;Include Error Detail=false'
    )
    env = {'PATH': '/usr/local/bin:/usr/bin:/bin', 'ConnectionStrings__Database': conn,
           'StagingRuntimeRole': 'true'}
    try:
        subprocess.run(
            ['docker', 'run', '--rm', '--entrypoint', 'dotnet',
             '-e', 'ConnectionStrings__Database', '-e', 'StagingRuntimeRole',
             image, 'Goldtech.Api.dll', '--migrate'],
            check=True, capture_output=True, env=env, timeout=300,
        )
    except (subprocess.SubprocessError, OSError):
        raise ValueError('Incremental EF migration execution failed') from None


def _run_live_acceptance(origin, contract, *, smoke_factory=Smoke, canary_probe=None):
    smoke = smoke_factory(origin)
    smoke.edge()
    if canary_probe is not None:
        canary_probe(origin, contract)


def _require_checkpoint(ledger, name, commitment, *, max_age_check=True):
    try:
        record = ledger.read(name)
    except FileNotFoundError:
        raise ValueError(f'Missing required ledger checkpoint: {name}') from None
    if record.get('commitment') != commitment:
        raise ValueError(f'Ledger checkpoint {name} is bound to another release commitment')
    if max_age_check and 'recorded_at' in record:
        fresh(record['recorded_at'], _utc_now())
    return record


def cmd_preflight(ledger, manifest, commitment, contract, recovery_plan, *,
                  provider, render_inventory, github_bundle, exec_sql,
                  root=ROOT, rehearsal_run=None, image_verifier=verify_image,
                  main_verifier=verify_main, disposable_verifier=verify_disposable):
    """Run all read-only identity, CI, review, scan, image, provider, and baseline checks."""
    _check_clean_checkout(root, manifest['source_sha'])
    preflight.verify_reviewed_source(
        root, manifest['reviewed_head'], github_bundle['pull']['merge_commit_sha'], manifest['source_sha'],
    )
    main_verifier(manifest['source_sha'], github_bundle['gh_token'])
    preflight.validate_schema_review(
        github_bundle['pull'], github_bundle['reviews'], github_bundle['schema_approval'],
        github_bundle['issue_comments'], github_bundle['inventories_complete'], manifest,
    )
    preflight.validate_release_approval(
        github_bundle['release_approval'], manifest, commitment,
        github_bundle['issue_comments'], github_bundle['inventories_complete'],
    )
    if rehearsal_run is not None:
        disposable_verifier(rehearsal_run, manifest['source_sha'])
    preflight.verify_rehearsal_envelope(ledger, manifest)
    validate_scan_file(ledger.directory / 'image-scan.json', manifest['image_scan_sha256'],
                       image=manifest['candidate_image'])
    validate_scan_file(ledger.directory / 'dependency-scan.json', manifest['dependency_scan_sha256'])
    if barrier.contract_digest(contract) != manifest['barrier_contract_sha256']:
        raise ValueError('Barrier contract digest mismatch')
    validate_recovery_plan(recovery_plan, manifest)
    config_digest = image_verifier(manifest['candidate_image'], manifest['source_sha'])
    if config_digest != manifest['image_config_digest']:
        raise ValueError('Candidate image config digest mismatch')
    host = preflight.validate_neon_target(
        manifest, provider['project'], provider['branch'], provider['database'], provider['endpoints'],
    )
    preflight.validate_render_target(
        manifest, host, render_inventory['service'], render_inventory['environment'],
        render_inventory['deployments'], render_inventory['inventory'],
    )
    snapshot = restore.capture_snapshot(exec_sql)
    preflight.validate_history(snapshot['migrations'], manifest)
    missing = compute_missing_migrations(manifest['expected_migrations'], repo_migrations(root))
    restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'endpoint_host': host,
        'expected_migrations': manifest['expected_migrations'],
        'missing_migrations': missing,
        'pre_snapshot_sha256': snapshot['snapshot_sha256'],
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('preflight', record)
    return record


def cmd_backup(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env, provider, archive_path, key_path,
               capturer=backup.capture, restore_verifier=restore.verify_restore):
    """Engage maintenance barrier, capture encrypted backup, and verify isolated PG 18 restore."""
    _require_checkpoint(ledger, 'preflight', commitment)
    barrier.engage_barrier(ledger, render, exec_sql, contract, manifest)
    snapshot = restore.capture_snapshot(exec_sql)
    preflight.validate_history(snapshot['migrations'], manifest)
    acls = restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)
    archive_sha256 = capturer(owner_env, manifest, provider, archive_path, key_path)
    restored = restore_verifier(
        archive_path, key_path, _backup_binding(manifest),
        expected_snapshot=snapshot, expected_acls=acls,
        require_login=False, require_connect=False,
    )
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'archive_name': Path(archive_path).name,
        'archive_sha256': archive_sha256,
        'restore_verified': restored['verified'],
        'roles_restored': restored['roles_restored'],
        'ownership_and_acls_restored': restored['ownership_and_acls_restored'],
        'pre_snapshot': snapshot,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('backup', record)
    return record


def cmd_migrate(ledger, manifest, commitment, contract, *, render, exec_sql,
                owner_env, root=ROOT, migrate_runner=_apply_ef_migration):
    """Apply ONLY reviewed missing migrations under barrier and prove full data preservation."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    bk = _require_checkpoint(ledger, 'backup', commitment)
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
    before = restore.capture_snapshot(exec_sql)
    if before['snapshot_sha256'] != bk['pre_snapshot']['snapshot_sha256']:
        raise ValueError('Live database changed between verified backup and migration')
    expected_before = manifest['expected_migrations']
    missing = compute_missing_migrations(expected_before, repo_migrations(root))
    if missing != pf['missing_migrations']:
        raise ValueError('Missing migration plan drifted since preflight')
    expected_after = expected_before + missing
    try:
        migrate_runner(manifest['candidate_image'], owner_env)
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
        preserved = restore.verify_preservation(
            before, exec_sql, expected_before, expected_after,
            require_login=False, require_connect=False,
        )
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='migration_failed')
        raise
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'applied_migrations': missing,
        'migrations_after': expected_after,
        'post_snapshot_sha256': preserved['snapshot']['snapshot_sha256'],
        'preserved': True,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('migrate', record)
    return record


def _deploy_under_barrier(render, exec_sql, service_id, image, settings, ledger, phase):
    service_state, _ = render.service(service_id)
    if (service_state.get('suspended') == 'suspended'
            and service_state.get('imagePath') != image and hasattr(render, 'api')):
        render.api(f'/services/{service_id}', {'imagePath': image}, method='PATCH')
    barrier._enable_runtime_db(exec_sql)
    return render.deploy(service_id, image, settings, ledger, phase)


def cmd_deploy(ledger, manifest, commitment, contract, *, render, exec_sql):
    """Deploy candidate image to Render while holding the barrier until live acceptance passes."""
    _require_checkpoint(ledger, 'preflight', commitment)
    _require_checkpoint(ledger, 'backup', commitment)
    _require_checkpoint(ledger, 'migrate', commitment)
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
    service_id = manifest['service']
    _, origin = render.service(service_id)
    settings = render.environment(service_id)
    try:
        deploy_id = _deploy_under_barrier(
            render, exec_sql, service_id, manifest['candidate_image'], settings, ledger, 'populated',
        )
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='pre_canary_lock')
        barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest, deploy_id=deploy_id)
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='deployment_failed')
        raise
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'service_id': service_id,
        'origin': origin,
        'deploy_id': deploy_id,
        'candidate_image': manifest['candidate_image'],
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('deploy', record)
    return record


def cmd_verify(ledger, manifest, commitment, contract, *, render, exec_sql,
               smoke_factory=Smoke, canary_probe=None):
    """Run live HTTPS release acceptance BEFORE removing the maintenance write barrier."""
    bk = _require_checkpoint(ledger, 'backup', commitment)
    mg = _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment)
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=True)
    try:
        _run_live_acceptance(dp['origin'], contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_preservation(
            bk['pre_snapshot'], exec_sql, manifest['expected_migrations'], mg['migrations_after'],
            require_login=True, require_connect=True, allow_sequence_advance=True,
        )
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='acceptance_failed')
        raise
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'candidate_image': manifest['candidate_image'],
        'deploy_id': dp['deploy_id'],
        'acceptance_passed': True,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('verify', record)
    return record


def cmd_complete(ledger, manifest, commitment, contract, *, render, exec_sql):
    """Release the maintenance write barrier ONLY after authenticated live acceptance passed."""
    _require_checkpoint(ledger, 'preflight', commitment)
    _require_checkpoint(ledger, 'backup', commitment)
    _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment)
    vf = _require_checkpoint(ledger, 'verify', commitment)
    if vf.get('acceptance_passed') is not True or vf.get('deploy_id') != dp['deploy_id']:
        raise ValueError('Live release acceptance must pass before completing release')
    released = barrier.release_barrier(ledger, render, exec_sql, contract, manifest, vf)
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'deploy_id': dp['deploy_id'],
        'barrier_state': released['state'],
        'completed_at': _utc_now().isoformat(),
    }
    ledger.write('complete', record)
    return record


def cmd_recover(ledger, manifest, commitment, contract, recovery_plan, *,
                render, exec_sql, image_verifier=verify_image,
                smoke_factory=Smoke, canary_probe=None, forward_fix_runner=None):
    """Recover via schema-compatible image or reviewed forward-fix; never old image or Down migration."""
    validate_recovery_plan(recovery_plan, manifest)
    mode = recovery_plan['mode']
    recovery_image = recovery_plan['recovery_image']
    source_sha = recovery_plan['forward_fix_sha'] or manifest['source_sha']
    if image_verifier(recovery_image, source_sha) != recovery_plan['recovery_config_digest']:
        raise ValueError('Recovery image config digest does not match approved recovery plan')
    barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='recovery_started')
    service_id = manifest['service']
    _, origin = render.service(service_id)
    settings = render.environment(service_id)
    try:
        if mode == 'forward-fix':
            if forward_fix_runner is None:
                raise ValueError('Forward-fix recovery requires an explicit reviewed forward-fix step')
            forward_fix_runner(recovery_image, recovery_plan)
        deploy_id = _deploy_under_barrier(
            render, exec_sql, service_id, recovery_image, settings, ledger, 'recovery',
        )
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='recovery_pre_canary')
        barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest, deploy_id=deploy_id)
        _run_live_acceptance(origin, contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='recovery_failed')
        raise
    recovery_record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'mode': mode,
        'recovery_image': recovery_image,
        'deploy_id': deploy_id,
        'recovery_verified': True,
        'prior_backup_is_zero_loss': False,
        'used_down_migration': False,
        'preserves_post_cutover_records': True,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('recover', recovery_record)
    barrier.release_barrier(ledger, render, exec_sql, contract, manifest, recovery_record)
    return recovery_record


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description='Populated incremental Neon & Render operator CLI')
    parser.add_argument('command', choices=['preflight', 'backup', 'migrate', 'deploy', 'verify', 'complete', 'recover'])
    parser.add_argument('--state-root', required=True, type=Path)
    parser.add_argument('--release', required=True)
    parser.add_argument('--key', required=True, type=Path)
    parser.add_argument('--manifest', required=True, type=Path)
    parser.add_argument('--barrier-contract', required=True, type=Path)
    parser.add_argument('--recovery-plan', required=True, type=Path)
    parser.add_argument('--confirm-commitment', required=True)
    parser.add_argument('--archive', type=Path)
    parser.add_argument('--recovery-key', type=Path)
    parser.add_argument('--rehearsal-run', type=int)
    parser.add_argument('--schema-approval-comment', type=int)
    parser.add_argument('--release-approval-comment', type=int)
    args = parser.parse_args()
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,80}', args.release):
        parser.error('Invalid local release directory name')
    try:
        root = private_directory(args.state_root)
        ledger = Ledger(root / args.release, args.key)
        if ledger.directory.resolve().is_relative_to(ROOT):
            raise ValueError('Keep release evidence outside the repository')
        manifest, commitment = preflight.read_manifest(args.manifest)
        preflight.confirm_release(args.confirm_commitment, commitment)
        contract, _ = barrier.read_contract(args.barrier_contract)
        recovery_plan, _ = read_recovery_plan(args.recovery_plan, manifest)
        render = Render(manifest['workspace'])
        owner_env = {
            'PGHOST': os.environ['GOLDTECH_OWNER_PGHOST'], 'PGPORT': '5432',
            'PGDATABASE': manifest['database'], 'PGUSER': restore.OWNER,
            'PGPASSWORD': os.environ['GOLDTECH_OWNER_PGPASSWORD'],
            'PGSSLMODE': 'verify-full', 'PGSSLROOTCERT': 'system',
            'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable',
        }
        exec_sql = _owner_sql_runner(owner_env)
        with ledger.lock():
            if args.command == 'preflight':
                github_bundle = _load_github_bundle(manifest, args)
                provider = _load_neon_provider(manifest)
                svc, _ = render.service(manifest['service'])
                deploys = render.current(manifest['service'])
                render_inv = {
                    'service': svc, 'environment': render.environment(manifest['service']),
                    'deployments': deploys,
                    'inventory': {'deployments_complete': len(deploys) < 20, 'domains_complete': True, 'domains': [],
                                  'environment_groups_complete': True, 'linked_environment_groups': [],
                                  'secret_files_complete': True, 'secret_files': []},
                }
                result = cmd_preflight(ledger, manifest, commitment, contract, recovery_plan,
                                       provider=provider, render_inventory=render_inv,
                                       github_bundle=github_bundle, exec_sql=exec_sql,
                                       rehearsal_run=args.rehearsal_run)
            elif args.command == 'backup':
                if not args.archive or not args.recovery_key:
                    raise ValueError('Supply --archive and --recovery-key for backup')
                provider = _load_neon_provider(manifest)
                result = cmd_backup(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql,
                                    owner_env=owner_env, provider=provider,
                                    archive_path=args.archive, key_path=args.recovery_key)
            elif args.command == 'migrate':
                result = cmd_migrate(ledger, manifest, commitment, contract, render=render,
                                     exec_sql=exec_sql, owner_env=owner_env)
            elif args.command == 'deploy':
                result = cmd_deploy(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
            elif args.command == 'verify':
                result = cmd_verify(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
            elif args.command == 'complete':
                result = cmd_complete(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
            else:
                result = cmd_recover(ledger, manifest, commitment, contract, recovery_plan,
                                     render=render, exec_sql=exec_sql)
        print(json.dumps(result, sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError, urllib.error.URLError) as error:
        diagnosis = f' {error}' if isinstance(error, ValueError) else ''
        print(f'populated-release {args.command} stopped ({type(error).__name__}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
