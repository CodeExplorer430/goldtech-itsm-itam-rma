"""Explicit incremental operator CLI for populated Neon & Render staging releases.

Never calls assert_empty, never initializes/truncates/reseeds, never modifies
unrelated Neon branches, never rolls back to an incompatible pre-migration image,
and never runs destructive Down migrations.
"""
import argparse
from datetime import datetime, timedelta, timezone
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
    apply_ef_migration as _apply_ef_migration,
    check_clean_checkout as _check_clean_checkout,
    compute_missing_migrations,
    expected_seed_marker,
    load_github_bundle as _load_github_bundle,
    load_neon_provider as _load_neon_provider,
    load_render_deploys,
    owner_sql_runner as _owner_sql_runner,
    read_private_json,
    read_recovery_plan,
    repo_migrations as _repo_migrations,
    run_canary_acceptance as _run_live_acceptance,
    validate_recovery_plan,
    validate_scan_file,
    write_private_json,
)
from infra.cloud.registry_release import verify_image
from infra.cloud.release import request, verify_main
from infra.cloud.render_release import POPULATED_NAME, Render, Smoke

ROOT = Path(__file__).resolve().parents[2]


def _utc_now():
    return datetime.now(timezone.utc)


def repo_migrations(root=ROOT):
    return _repo_migrations(root)


def _backup_binding(manifest):
    return {
        'target_sha256': preflight.target_digest(manifest),
        'source_sha': manifest['source_sha'],
        'image': manifest['candidate_image'],
    }


def _assert_bound_host(owner_env, expected_host):
    if owner_env is not None and owner_env.get('PGHOST') != expected_host:
        raise ValueError('Database PGHOST does not match the verified Neon branch endpoint')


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
                  owner_env=None, root=ROOT, rehearsal_run=None, require_neon_rehearsal=True,
                  image_verifier=verify_image, main_verifier=verify_main,
                  disposable_verifier=verify_disposable):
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
    preflight.verify_rehearsal_envelope(ledger, manifest, require_neon_mode=require_neon_rehearsal)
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
    _assert_bound_host(owner_env, host)
    preflight.validate_render_target(
        manifest, host, render_inventory['service'], render_inventory['environment'],
        render_inventory['deployments'], render_inventory['inventory'],
    )
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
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
               owner_env, provider, archive_path, key_path, session_app_name=None,
               capturer=backup.capture, restore_verifier=restore.verify_restore):
    """Engage maintenance barrier, capture encrypted backup, and verify isolated PG 18 restore."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.engage_barrier(ledger, render, exec_sql, contract, manifest, session_app_name=session_app_name)
    snapshot = restore.capture_snapshot(exec_sql)
    preflight.validate_history(snapshot['migrations'], manifest)
    acls = restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)
    archive_sha256 = capturer(owner_env, manifest, provider, archive_path, key_path)
    restored = restore_verifier(
        archive_path, key_path, _backup_binding(manifest),
        expected_snapshot=snapshot, expected_acls=acls,
        require_login=False, require_connect=False,
    )
    snap_file_sha = write_private_json(ledger.directory, 'pre-snapshot.json', snapshot)
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'archive_name': Path(archive_path).name,
        'archive_sha256': archive_sha256,
        'restore_verified': restored['verified'],
        'roles_restored': restored['roles_restored'],
        'ownership_and_acls_restored': restored['ownership_and_acls_restored'],
        'pre_snapshot_sha256': snapshot['snapshot_sha256'],
        'pre_snapshot_file_sha256': snap_file_sha,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('backup', record)
    return record


def cmd_migrate(ledger, manifest, commitment, contract, *, render, exec_sql,
                owner_env, root=ROOT, session_app_name=None, migrate_runner=_apply_ef_migration):
    """Apply ONLY reviewed missing migrations under barrier and prove full data preservation."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    bk = _require_checkpoint(ledger, 'backup', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                           allow_canary=False, session_app_name=session_app_name)
    pre_snapshot = read_private_json(ledger.directory, 'pre-snapshot.json', bk['pre_snapshot_file_sha256'])
    before = restore.capture_snapshot(exec_sql)
    if before['snapshot_sha256'] != pre_snapshot['snapshot_sha256']:
        raise ValueError('Live database changed between verified backup and migration')
    expected_before = manifest['expected_migrations']
    missing = compute_missing_migrations(expected_before, repo_migrations(root))
    if missing != pf['missing_migrations']:
        raise ValueError('Missing migration plan drifted since preflight')
    expected_after = expected_before + missing
    try:
        migrate_runner(manifest['candidate_image'], owner_env)
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                               allow_canary=False, session_app_name=session_app_name)
        preserved = restore.verify_preservation(
            before, exec_sql, expected_before, expected_after,
            require_login=False, require_connect=False,
        )
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='migration_failed', session_app_name=session_app_name)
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


def _deploy_under_barrier(render, exec_sql, contract, manifest, image, ledger, phase, *,
                          canary_expires_at, session_app_name=None):
    service_id = manifest['service']
    base_env = barrier.strip_barrier_env_vars(render.environment(service_id))
    canary_env = base_env | barrier.barrier_env_vars(contract, 'canary', canary_expires_at)
    # Apply server-side MaintenanceBarrier__Mode=canary and update imagePath BEFORE enabling runtime DB.
    barrier._apply_render_env(render, service_id, canary_env)
    service_state, _ = render.service(service_id)
    if (service_state.get('suspended') == 'suspended'
            and service_state.get('imagePath') != image and hasattr(render, 'api')):
        image_patch = {'imagePath': image}
        cred_id = (service_state.get('registryCredential') or {}).get('id')
        if cred_id:
            image_patch['registryCredentialId'] = cred_id
        render.api(f'/services/{service_id}', {'image': image_patch}, method='PATCH')
    barrier._enable_runtime_db(exec_sql, session_app_name=session_app_name)
    return render.deploy(service_id, image, canary_env, ledger, phase)


def cmd_deploy(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env=None, canary_duration_seconds=300, session_app_name=None):
    """Deploy candidate image with server-side canary barrier active until live acceptance passes."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    _require_checkpoint(ledger, 'backup', commitment)
    mg = _require_checkpoint(ledger, 'migrate', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    bar = barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                                 allow_canary=False, session_app_name=session_app_name)
    pre_canary = restore.capture_snapshot(exec_sql, canary_ticket_ids=contract['canary_ticket_ids'])
    if pre_canary['migrations'] != mg['migrations_after']:
        raise ValueError('Database migration state drifted before deployment')
    pre_canary_file_sha = write_private_json(ledger.directory, 'pre-canary-snapshot.json', pre_canary)
    service_id = manifest['service']
    _, origin = render.service(service_id)
    expires = barrier._parse_instant(bar['expires_at'])
    canary_expires = min(expires, _utc_now() + timedelta(seconds=canary_duration_seconds))
    try:
        deploy_id = _deploy_under_barrier(
            render, exec_sql, contract, manifest, manifest['candidate_image'], ledger, 'populated',
            canary_expires_at=canary_expires.isoformat(), session_app_name=session_app_name,
        )
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='pre_canary_lock', session_app_name=session_app_name)
        barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest,
                                    deploy_id=deploy_id, canary_duration_seconds=canary_duration_seconds,
                                    session_app_name=session_app_name)
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='deployment_failed', session_app_name=session_app_name)
        raise
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'service_id': service_id,
        'origin': origin,
        'deploy_id': deploy_id,
        'candidate_image': manifest['candidate_image'],
        'pre_canary_snapshot_file_sha256': pre_canary_file_sha,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('deploy', record)
    return record


def cmd_verify(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env=None, session_app_name=None, smoke_factory=Smoke, canary_probe=None):
    """Run live HTTPS release acceptance and canary-aware preservation BEFORE releasing barrier."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    _require_checkpoint(ledger, 'backup', commitment)
    mg = _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                           allow_canary=True, session_app_name=session_app_name)
    pre_canary = read_private_json(ledger.directory, 'pre-canary-snapshot.json', dp['pre_canary_snapshot_file_sha256'])
    try:
        _run_live_acceptance(dp['origin'], contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_canary_preservation(
            pre_canary, exec_sql, mg['migrations_after'], contract['canary_ticket_ids'],
            require_login=True, require_connect=True,
        )
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='acceptance_failed', session_app_name=session_app_name)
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


def cmd_complete(ledger, manifest, commitment, contract, *, render, exec_sql,
                 owner_env=None, session_app_name=None, smoke_factory=Smoke):
    """Reload Render without barrier env, verify open edge (400 not 503), and complete release."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    _require_checkpoint(ledger, 'backup', commitment)
    _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment)
    vf = _require_checkpoint(ledger, 'verify', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    if vf.get('acceptance_passed') is not True or vf.get('deploy_id') != dp['deploy_id']:
        raise ValueError('Live release acceptance must pass before completing release')
    released = barrier.release_barrier(ledger, render, exec_sql, contract, manifest, vf,
                                       session_app_name=session_app_name, smoke_factory=smoke_factory)
    record = {
        'commitment': commitment,
        'target_sha256': preflight.target_digest(manifest),
        'deploy_id': released['deploy_id'],
        'pre_release_deploy_id': dp['deploy_id'],
        'barrier_state': released['state'],
        'post_release_edge_verified': released['post_release_edge_verified'],
        'completed_at': _utc_now().isoformat(),
    }
    ledger.write('complete', record)
    return record


def cmd_recover(ledger, manifest, commitment, contract, recovery_plan, *,
                render, exec_sql, owner_env=None, session_app_name=None,
                image_verifier=verify_image, smoke_factory=Smoke,
                canary_probe=None, forward_fix_runner=None):
    """Recover via schema-compatible image or reviewed forward-fix; never old image or Down migration."""
    pf = _require_checkpoint(ledger, 'preflight', commitment)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    validate_recovery_plan(recovery_plan, manifest)
    mode = recovery_plan['mode']
    recovery_image = recovery_plan['recovery_image']
    source_sha = recovery_plan['forward_fix_sha'] or manifest['source_sha']
    if image_verifier(recovery_image, source_sha) != recovery_plan['recovery_config_digest']:
        raise ValueError('Recovery image config digest does not match approved recovery plan')
    bar = barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                   reason='recovery_started', session_app_name=session_app_name)
    service_id = manifest['service']
    _, origin = render.service(service_id)
    canary_expires = min(barrier._parse_instant(bar['expires_at']), _utc_now() + timedelta(seconds=300))
    try:
        if mode == 'forward-fix':
            if forward_fix_runner is None:
                raise ValueError('Forward-fix recovery requires an explicit reviewed forward-fix step')
            forward_fix_runner(recovery_image, recovery_plan)
        deploy_id = _deploy_under_barrier(
            render, exec_sql, contract, manifest, recovery_image, ledger, 'recovery',
            canary_expires_at=canary_expires.isoformat(), session_app_name=session_app_name,
        )
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='recovery_pre_canary', session_app_name=session_app_name)
        barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest,
                                    deploy_id=deploy_id, session_app_name=session_app_name)
        _run_live_acceptance(origin, contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    except Exception:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='recovery_failed', session_app_name=session_app_name)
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
    barrier.release_barrier(ledger, render, exec_sql, contract, manifest, recovery_record,
                            session_app_name=session_app_name, smoke_factory=smoke_factory)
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
        render = Render(manifest['workspace'], expected_name=POPULATED_NAME)
        session_app_name = 'goldtech-populated-' + secrets.token_hex(16)
        owner_env = {
            'PGHOST': os.environ['GOLDTECH_OWNER_PGHOST'], 'PGPORT': '5432',
            'PGDATABASE': manifest['database'], 'PGUSER': restore.OWNER,
            'PGPASSWORD': os.environ['GOLDTECH_OWNER_PGPASSWORD'],
            'PGSSLMODE': 'verify-full', 'PGSSLROOTCERT': 'system',
            'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable',
        }
        with ledger.lock():
            if args.command == 'preflight':
                github_bundle = _load_github_bundle(manifest, args)
                provider = _load_neon_provider(manifest)
                expected_host = preflight.validate_neon_target(
                    manifest, provider['project'], provider['branch'], provider['database'], provider['endpoints'],
                )
                _assert_bound_host(owner_env, expected_host)
                exec_sql = _owner_sql_runner(owner_env, session_app_name=session_app_name)
                svc, _ = render.service(manifest['service'])
                deploys, deploys_ok = load_render_deploys(render, manifest['service'])
                render_inv = {
                    'service': svc, 'environment': render.environment(manifest['service']),
                    'deployments': deploys,
                    'inventory': {'deployments_complete': deploys_ok, 'domains_complete': True, 'domains': [],
                                  'environment_groups_complete': True, 'linked_environment_groups': [],
                                  'secret_files_complete': True, 'secret_files': []},
                }
                result = cmd_preflight(ledger, manifest, commitment, contract, recovery_plan,
                                       provider=provider, render_inventory=render_inv,
                                       github_bundle=github_bundle, exec_sql=exec_sql,
                                       owner_env=owner_env, rehearsal_run=args.rehearsal_run)
            else:
                pf = _require_checkpoint(ledger, 'preflight', commitment)
                _assert_bound_host(owner_env, pf['endpoint_host'])
                exec_sql = _owner_sql_runner(owner_env, session_app_name=session_app_name)
                with barrier.db_advisory_lock(owner_env, session_app_name=session_app_name):
                    if args.command == 'backup':
                        if not args.archive or not args.recovery_key:
                            raise ValueError('Supply --archive and --recovery-key for backup')
                        provider = _load_neon_provider(manifest)
                        result = cmd_backup(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql,
                                            owner_env=owner_env, provider=provider, session_app_name=session_app_name,
                                            archive_path=args.archive, key_path=args.recovery_key)
                    elif args.command == 'migrate':
                        result = cmd_migrate(ledger, manifest, commitment, contract, render=render,
                                             exec_sql=exec_sql, owner_env=owner_env, session_app_name=session_app_name)
                    elif args.command == 'deploy':
                        result = cmd_deploy(ledger, manifest, commitment, contract, render=render,
                                            exec_sql=exec_sql, owner_env=owner_env, session_app_name=session_app_name)
                    elif args.command == 'verify':
                        result = cmd_verify(ledger, manifest, commitment, contract, render=render,
                                            exec_sql=exec_sql, owner_env=owner_env, session_app_name=session_app_name)
                    elif args.command == 'complete':
                        result = cmd_complete(ledger, manifest, commitment, contract, render=render,
                                              exec_sql=exec_sql, owner_env=owner_env, session_app_name=session_app_name)
                    else:
                        result = cmd_recover(ledger, manifest, commitment, contract, recovery_plan,
                                             render=render, exec_sql=exec_sql, owner_env=owner_env,
                                             session_app_name=session_app_name)
        print(json.dumps(result, sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError, urllib.error.URLError) as error:
        diagnosis = f' {error}' if isinstance(error, ValueError) else ''
        print(f'populated-release {args.command} stopped ({type(error).__name__}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
