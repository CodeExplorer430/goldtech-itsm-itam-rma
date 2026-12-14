"""Explicit incremental operator CLI for populated Neon & Render staging releases.

Never calls assert_empty, never initializes/truncates/reseeds, never modifies
unrelated Neon branches, never rolls back to an incompatible pre-migration image,
and never runs destructive Down migrations.
"""
from datetime import datetime, timezone
import json, os, re, secrets, subprocess, sys, urllib.error
from pathlib import Path

from infra.cloud import (
    populated_backup as backup, populated_barrier as barrier,
    populated_preflight as preflight, populated_restore as restore,
)
from infra.cloud.durable_evidence import Ledger, private_directory
from infra.cloud.migration_artifact import fresh, verify_disposable
from infra.cloud.populated_canary import build_forward_fix_runner, build_http_canary_probe, read_canary_credentials
from infra.cloud.populated_deploy import (
    allocate_recovery_attempt, build_cli_parser, build_render_inventory,
    complete_recovery_attempt, deploy_two_stage_canary, owner_env_from_os, revalidate_transition,
)
from infra.cloud.populated_recovery import (
    RECOVERY_FIELDS, RECOVERY_PREFIX, apply_ef_migration as _apply_ef_migration,
    check_clean_checkout as _check_clean_checkout, compute_missing_migrations, expected_seed_marker,
    load_github_bundle as _load_github_bundle, load_neon_provider as _load_neon_provider,
    load_release_approval_bundle as _load_release_approval_bundle, load_render_deploys,
    owner_sql_runner as _owner_sql_runner, read_private_json, read_recovery_plan,
    repo_migrations as _repo_migrations, run_canary_acceptance as _run_live_acceptance,
    validate_recovery_plan, validate_scan_file, write_private_json,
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
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'endpoint_host': host, 'release_approval_comment_id': github_bundle['release_approval']['id'],
        'expected_migrations': manifest['expected_migrations'], 'missing_migrations': missing,
        'pre_snapshot_sha256': snapshot['snapshot_sha256'], 'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('preflight', record)
    return record


def _begin_transition(ledger, manifest, commitment, owner_env, *, render, lock_guard=None,
                      auth_bundle=None, main_verifier=None, image_verifier=None,
                      require_fresh_auth=False, expected_image=None,
                      expected_config_digest=None, expected_source_sha=None,
                      allow_barrier_vars=True, max_age_check=True):
    pf = _require_checkpoint(ledger, 'preflight', commitment, max_age_check=max_age_check)
    _assert_bound_host(owner_env, pf['endpoint_host'])
    _, origin, _ = revalidate_transition(
        manifest, commitment, pf, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier,
        image_verifier=image_verifier, require_fresh_auth=require_fresh_auth,
        expected_image=expected_image, expected_config_digest=expected_config_digest,
        expected_source_sha=expected_source_sha, allow_barrier_vars=allow_barrier_vars,
    )
    return pf, origin


def cmd_backup(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env, provider, archive_path, key_path, session_app_name=None,
               capturer=backup.capture, restore_verifier=restore.verify_restore,
               lock_guard=None, auth_bundle=None, main_verifier=None,
               image_verifier=None, require_fresh_auth=False):
    """Revalidate invariants, engage maintenance barrier, capture encrypted backup, verify PG 18 restore."""
    _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth, allow_barrier_vars=False,
    )
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.engage_barrier(ledger, render, exec_sql, contract, manifest,
                           session_app_name=session_app_name, lock_guard=lock_guard)
    snapshot = restore.capture_snapshot(exec_sql)
    preflight.validate_history(snapshot['migrations'], manifest)
    acls = restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)
    if lock_guard is not None:
        lock_guard.assert_held()
    archive_sha256 = capturer(owner_env, manifest, provider, archive_path, key_path)
    restored = restore_verifier(
        archive_path, key_path, _backup_binding(manifest),
        expected_snapshot=snapshot, expected_acls=acls, require_login=False, require_connect=False,
    )
    if restored.get('post_restore_invalidation_verified') is not True:
        raise ValueError('Backup restore verification failed post-restore security invalidation check')
    snap_file_sha = write_private_json(ledger.directory, 'pre-snapshot.json', snapshot)
    record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'archive_name': Path(archive_path).name, 'archive_sha256': archive_sha256,
        'restore_verified': restored['verified'], 'roles_restored': restored['roles_restored'],
        'ownership_and_acls_restored': restored['ownership_and_acls_restored'],
        'post_restore_invalidation_verified': True, 'pre_snapshot_sha256': snapshot['snapshot_sha256'],
        'pre_snapshot_file_sha256': snap_file_sha, 'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('backup', record); return record


def cmd_migrate(ledger, manifest, commitment, contract, *, render, exec_sql,
                owner_env, root=ROOT, session_app_name=None, migrate_runner=_apply_ef_migration,
                lock_guard=None, auth_bundle=None, main_verifier=None,
                image_verifier=None, require_fresh_auth=False):
    """Apply ONLY reviewed missing migrations under barrier and prove full data preservation."""
    pf, _ = _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth,
    )
    bk = _require_checkpoint(ledger, 'backup', commitment)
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
        if lock_guard is not None:
            lock_guard.assert_held()
        if migrate_runner is _apply_ef_migration:
            migrate_runner(manifest['candidate_image'], owner_env, exec_sql=exec_sql,
                           operation='populated-migrate', expected_before=expected_before, expected_after=expected_after)
        else:
            migrate_runner(manifest['candidate_image'], owner_env)
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                               allow_canary=False, session_app_name=session_app_name)
        preserved = restore.verify_preservation(before, exec_sql, expected_before, expected_after,
                                                require_login=False, require_connect=False)
    except Exception as exc:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='migration_failed', root_error=exc, session_app_name=session_app_name)
        raise
    record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'applied_migrations': missing, 'migrations_after': expected_after,
        'post_snapshot_sha256': preserved['snapshot']['snapshot_sha256'],
        'preserved': True, 'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('migrate', record)
    return record


def _deploy_under_barrier(render, exec_sql, contract, manifest, image, ledger, phase, *,
                          commitment=None, canary_duration_seconds=300, canary_expires_at=None,
                          session_app_name=None, smoke_factory=Smoke, lock_guard=None):
    return deploy_two_stage_canary(
        ledger, manifest, commitment or preflight.validate_manifest(manifest), contract,
        render=render, exec_sql=exec_sql, image=image, phase=phase,
        canary_duration_seconds=canary_duration_seconds, canary_expires_at=canary_expires_at,
        session_app_name=session_app_name, smoke_factory=smoke_factory, lock_guard=lock_guard,
    )[0]


def cmd_deploy(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env=None, canary_duration_seconds=300, canary_expires_at=None,
               session_app_name=None, smoke_factory=Smoke, lock_guard=None,
               auth_bundle=None, main_verifier=None, image_verifier=None, require_fresh_auth=False):
    """Two-stage deploy: closed (DB locked) -> verify -> unlock -> canary with immutable expiry."""
    _, origin = _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth,
    )
    _require_checkpoint(ledger, 'backup', commitment)
    mg = _require_checkpoint(ledger, 'migrate', commitment)
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                           allow_canary=False, session_app_name=session_app_name)
    pre_canary = restore.capture_snapshot(exec_sql, canary_ticket_ids=contract['canary_ticket_ids'])
    if pre_canary['migrations'] != mg['migrations_after']:
        raise ValueError('Database migration state drifted before deployment')
    pre_canary_file_sha = write_private_json(ledger.directory, 'pre-canary-snapshot.json', pre_canary)
    try:
        deploy_id, closed_deploy_id, persisted_canary_expires = deploy_two_stage_canary(
            ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql,
            image=manifest['candidate_image'], phase='populated',
            canary_duration_seconds=canary_duration_seconds, canary_expires_at=canary_expires_at,
            session_app_name=session_app_name, smoke_factory=smoke_factory, lock_guard=lock_guard,
        )
    except Exception as exc:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='deployment_failed', root_error=exc, session_app_name=session_app_name)
        raise
    record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'service_id': manifest['service'], 'origin': origin, 'deploy_id': deploy_id,
        'closed_deploy_id': closed_deploy_id, 'canary_expires_at': persisted_canary_expires,
        'candidate_image': manifest['candidate_image'],
        'pre_canary_snapshot_file_sha256': pre_canary_file_sha, 'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('deploy', record)
    return record


def cmd_verify(ledger, manifest, commitment, contract, *, render, exec_sql,
               owner_env=None, session_app_name=None, smoke_factory=Smoke, canary_probe=None,
               require_canary_probe=False, lock_guard=None, auth_bundle=None, main_verifier=None,
               image_verifier=None, require_fresh_auth=False):
    """Run live HTTPS release acceptance and canary-aware preservation BEFORE releasing barrier."""
    if require_canary_probe and canary_probe is None:
        raise ValueError('Authenticated canary probe is required for release verification')
    _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth,
    )
    _require_checkpoint(ledger, 'backup', commitment)
    mg = _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment)
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                           allow_canary=True, session_app_name=session_app_name)
    pre_canary = read_private_json(ledger.directory, 'pre-canary-snapshot.json', dp['pre_canary_snapshot_file_sha256'])
    try:
        if lock_guard is not None:
            lock_guard.assert_held()
        _run_live_acceptance(dp['origin'], contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_canary_preservation(
            pre_canary, exec_sql, mg['migrations_after'], contract['canary_ticket_ids'],
            require_login=True, require_connect=True, canary_accounts=contract['canary_accounts'],
            allowed_canary_operations=contract['allowed_canary_operations'],
        )
    except Exception as exc:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest,
                                 reason='acceptance_failed', root_error=exc, session_app_name=session_app_name)
        raise
    record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'candidate_image': manifest['candidate_image'], 'deploy_id': dp['deploy_id'],
        'acceptance_passed': True, 'canary_probe_executed': canary_probe is not None,
        'recorded_at': _utc_now().isoformat(),
    }
    ledger.write('verify', record)
    return record


def cmd_complete(ledger, manifest, commitment, contract, *, render, exec_sql,
                 owner_env=None, session_app_name=None, smoke_factory=Smoke,
                 lock_guard=None, auth_bundle=None, main_verifier=None,
                 image_verifier=None, require_fresh_auth=False):
    """Reload Render without barrier env, verify open edge (400 not 503), and complete release."""
    _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth,
    )
    _require_checkpoint(ledger, 'backup', commitment); _require_checkpoint(ledger, 'migrate', commitment)
    dp = _require_checkpoint(ledger, 'deploy', commitment); vf = _require_checkpoint(ledger, 'verify', commitment)
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    if vf.get('acceptance_passed') is not True or vf.get('deploy_id') != dp['deploy_id']:
        raise ValueError('Live release acceptance must pass before completing release')
    released = barrier.release_barrier(
        ledger, render, exec_sql, contract, manifest, vf,
        session_app_name=session_app_name, smoke_factory=smoke_factory, lock_guard=lock_guard,
    )
    record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'deploy_id': released['deploy_id'], 'pre_release_deploy_id': dp['deploy_id'],
        'barrier_state': released['state'], 'post_release_edge_verified': released['post_release_edge_verified'],
        'completed_at': _utc_now().isoformat(),
    }
    ledger.write('complete', record)
    return record


def cmd_recover(ledger, manifest, commitment, contract, recovery_plan, *,
                render, exec_sql, owner_env=None, session_app_name=None,
                image_verifier=verify_image, smoke_factory=Smoke, canary_probe=None,
                require_canary_probe=False, forward_fix_runner=None, recovery_duration_seconds=None,
                canary_duration_seconds=None, now=None, lock_guard=None, auth_bundle=None,
                main_verifier=None, require_fresh_auth=False):
    """Recover via schema-compatible image or reviewed forward-fix; never old image or Down migration."""
    validate_recovery_plan(recovery_plan, manifest)
    mode, recovery_image = recovery_plan['mode'], recovery_plan['recovery_image']
    if mode == 'forward-fix' and forward_fix_runner is None:
        raise ValueError('Forward-fix recovery requires an explicit reviewed forward-fix step')
    if require_canary_probe and canary_probe is None:
        raise ValueError('Authenticated canary probe is required for recovery verification')
    source_sha = recovery_plan['forward_fix_sha'] or manifest['source_sha']
    _, origin = _begin_transition(
        ledger, manifest, commitment, owner_env, render=render, lock_guard=lock_guard,
        auth_bundle=auth_bundle, main_verifier=main_verifier, image_verifier=image_verifier,
        require_fresh_auth=require_fresh_auth, expected_image=recovery_image,
        expected_config_digest=recovery_plan['recovery_config_digest'],
        expected_source_sha=source_sha, max_age_check=False,
    )
    restore.verify_seed_target_marker(exec_sql, expected_seed_marker(manifest))
    instant = now or _utc_now()
    attempt = allocate_recovery_attempt(ledger, manifest, commitment, recovery_plan, now=instant)
    barrier.reengage_barrier(
        ledger, render, exec_sql, contract, manifest, reason='recovery_started',
        now=instant, session_app_name=session_app_name,
        fresh_recovery_window=True, recovery_duration_seconds=recovery_duration_seconds,
    )
    try:
        if mode == 'forward-fix':
            if lock_guard is not None:
                lock_guard.assert_held()
            forward_fix_runner(recovery_image, recovery_plan)
        recovery_canary_seconds = canary_duration_seconds if canary_duration_seconds is not None else min(1800, contract['max_duration_seconds'])
        deploy_id, closed_deploy_id, _ = deploy_two_stage_canary(
            ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql,
            image=recovery_image, phase=attempt['canary_phase'], closed_phase=attempt['closed_phase'],
            canary_duration_seconds=recovery_canary_seconds,
            now=instant, session_app_name=session_app_name, smoke_factory=smoke_factory, lock_guard=lock_guard,
        )
        _run_live_acceptance(origin, contract, smoke_factory=smoke_factory, canary_probe=canary_probe)
        restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    except Exception as exc:
        barrier.reengage_barrier(ledger, render, exec_sql, contract, manifest, reason='recovery_failed',
                                 root_error=exc, now=instant, session_app_name=session_app_name)
        raise
    recovery_record = {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'], 'mode': mode,
        'attempt_id': attempt['attempt_id'], 'attempt_number': attempt['attempt_number'],
        'recovery_image': recovery_image, 'deploy_id': deploy_id, 'closed_deploy_id': closed_deploy_id,
        'recovery_verified': True, 'canary_probe_executed': canary_probe is not None,
        'prior_backup_is_zero_loss': False, 'used_down_migration': False,
        'preserves_post_cutover_records': True, 'recorded_at': instant.isoformat(),
    }
    released = barrier.release_barrier(
        ledger, render, exec_sql, contract, manifest, recovery_record, now=instant,
        session_app_name=session_app_name, smoke_factory=smoke_factory,
        lock_guard=lock_guard, release_phase=attempt['release_phase'],
    )
    recovery_record['release_deploy_id'] = released['deploy_id']
    complete_recovery_attempt(ledger, attempt, deploy_id=deploy_id,
                              release_deploy_id=released['deploy_id'], now=instant)
    ledger.write('recover', recovery_record)
    return recovery_record


def _dispatch_cli(args, ledger, manifest, commitment, contract, recovery_plan, render, owner_env, session_app_name):
    if args.command == 'preflight':
        github_bundle = _load_github_bundle(manifest, args)
        provider = _load_neon_provider(manifest)
        _assert_bound_host(owner_env, preflight.validate_neon_target(
            manifest, provider['project'], provider['branch'], provider['database'], provider['endpoints'],
        ))
        return cmd_preflight(
            ledger, manifest, commitment, contract, recovery_plan, provider=provider,
            render_inventory=build_render_inventory(render, manifest['service'], load_render_deploys),
            github_bundle=github_bundle, exec_sql=_owner_sql_runner(owner_env, session_app_name=session_app_name),
            owner_env=owner_env, rehearsal_run=args.rehearsal_run,
        )
    pf = _require_checkpoint(ledger, 'preflight', commitment, max_age_check=(args.command != 'recover'))
    _assert_bound_host(owner_env, pf['endpoint_host'])
    exec_sql = _owner_sql_runner(owner_env, session_app_name=session_app_name)
    auth_bundle = _load_release_approval_bundle(args.release_approval_comment or pf.get('release_approval_comment_id'))
    canary_probe = None
    if args.command in ('verify', 'recover'):
        if not getattr(args, 'canary_credentials', None):
            raise ValueError('Supply --canary-credentials for authenticated canary verification')
        canary_probe = build_http_canary_probe(
            read_canary_credentials(args.canary_credentials, contract), exec_sql=exec_sql,
        )
    with barrier.db_advisory_lock(owner_env, session_app_name=session_app_name, exec_sql=exec_sql) as lock_guard:
        common = dict(
            render=render, exec_sql=exec_sql, owner_env=owner_env, session_app_name=session_app_name,
            lock_guard=lock_guard, auth_bundle=auth_bundle, main_verifier=verify_main,
            image_verifier=verify_image, require_fresh_auth=True,
        )
        if args.command == 'backup':
            if not args.archive or not args.recovery_key:
                raise ValueError('Supply --archive and --recovery-key for backup')
            return cmd_backup(ledger, manifest, commitment, contract, provider=_load_neon_provider(manifest),
                              archive_path=args.archive, key_path=args.recovery_key, **common)
        if args.command == 'verify':
            return cmd_verify(ledger, manifest, commitment, contract,
                              canary_probe=canary_probe, require_canary_probe=True, **common)
        if args.command == 'recover':
            ff = build_forward_fix_runner(owner_env, exec_sql, manifest, recovery_plan, root=ROOT) \
                if recovery_plan['mode'] == 'forward-fix' else None
            return cmd_recover(ledger, manifest, commitment, contract, recovery_plan, canary_probe=canary_probe,
                               require_canary_probe=True, forward_fix_runner=ff, **common)
        return {'migrate': cmd_migrate, 'deploy': cmd_deploy, 'complete': cmd_complete}[args.command](
            ledger, manifest, commitment, contract, **common,
        )


def main():
    os.umask(0o077)
    parser = build_cli_parser()
    args = parser.parse_args()
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,80}', args.release):
        parser.error('Invalid local release directory name')
    try:
        ledger = Ledger(private_directory(args.state_root) / args.release, args.key)
        if ledger.directory.resolve().is_relative_to(ROOT):
            raise ValueError('Keep release evidence outside the repository')
        manifest, commitment = preflight.read_manifest(args.manifest)
        preflight.confirm_release(args.confirm_commitment, commitment)
        contract, _ = barrier.read_contract(args.barrier_contract)
        recovery_plan, _ = read_recovery_plan(args.recovery_plan, manifest)
        render = Render(manifest['workspace'], expected_name=POPULATED_NAME)
        with ledger.lock():
            result = _dispatch_cli(
                args, ledger, manifest, commitment, contract, recovery_plan,
                render, owner_env_from_os(manifest, restore.OWNER),
                'goldtech-populated-' + secrets.token_hex(16),
            )
        print(json.dumps(result, sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError, urllib.error.URLError) as error:
        diagnosis = f' {error}' if isinstance(error, ValueError) else ''
        print(f'populated-release {args.command} stopped ({type(error).__name__}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
