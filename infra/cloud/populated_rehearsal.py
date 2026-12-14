"""Populated incremental release rehearsal harness (isolated PG 18 container or disposable Neon child)."""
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
import tempfile

from infra.cloud import populated_backup as backup
from infra.cloud import populated_barrier as barrier
from infra.cloud import populated_preflight as preflight
from infra.cloud import populated_release as release
from infra.cloud import populated_restore as restore
from infra.cloud.durable_evidence import Ledger, canonical, private_directory
from infra.cloud.populated_recovery import (
    expected_seed_marker,
    resolve_neon_branch_endpoint,
    write_private_json,
)
from infra.cloud.populated_rehearsal_sql import (
    BASELINE_MIGRATIONS,
    GRANTS_SQL as _GRANTS_SQL,
    MISSING_MIGRATION,
    MISSING_MIGRATION_SQL as _MISSING_MIGRATION_SQL,
    SimulatedRender as _SimulatedRender,
    cleanup_container as _cleanup_container,
    make_rehearsal_smoke as _make_rehearsal_smoke,
    start_local_pg18 as _start_local_pg18,
    validate_disposable_neon_branch,
)


def _run_rehearsal_pipeline(ledger, manifest, contract, recovery_plan, *,
                            mode, executed_image, exec_sql, dump_fn, runtime_connect_probe,
                            apply_missing_migration, apply_bad_migration,
                            inject_grant_drift, repair_grant_drift, session_app_name=None,
                            missing_migrations=None, event_recorder=None):
    commitment = preflight.validate_manifest(manifest)
    release.validate_recovery_plan(recovery_plan, manifest)
    if barrier.contract_digest(contract) != manifest['barrier_contract_sha256']:
        raise ValueError('Barrier contract mismatch in rehearsal')
    missing = list(missing_migrations) if missing_migrations is not None else [MISSING_MIGRATION]
    render = _SimulatedRender(manifest)
    checks = {name: False for name in preflight.REHEARSAL_CHECKS}

    # 1. Pre-migration check & engage maintenance barrier
    pre_acls_open = restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    assert pre_acls_open['checks']['runtime_attributes_ok']
    barrier.engage_barrier(ledger, render, exec_sql, contract, manifest, session_app_name=session_app_name)
    if runtime_connect_probe():
        raise ValueError('Runtime role could still connect while maintenance barrier was engaged')
    checks['maintenance_barrier_verified'] = True

    # 2. Capture snapshot, encrypted backup, and isolated PG 18 restore (with roles/ownership/ACLs)
    pre_snapshot = restore.capture_snapshot(exec_sql)
    preflight.validate_history(pre_snapshot['migrations'], manifest)
    pre_acls = restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)
    binding = {'target_sha256': preflight.target_digest(manifest),
               'source_sha': manifest['source_sha'], 'image': manifest['candidate_image']}
    with tempfile.TemporaryDirectory(prefix='goldtech-reh-bundle-') as tmp:
        root = Path(tmp)
        arch_dir = root / 'archive'; arch_dir.mkdir(mode=0o700)
        key_dir = root / 'key'; key_dir.mkdir(mode=0o700)
        key_path = key_dir / 'recovery-key'
        key_path.write_text(secrets.token_hex(32)); key_path.chmod(0o600)
        archive_path = arch_dir / 'rehearsal-pre.dump.gpg'
        db_dump, roles_sql = dump_fn()
        archive_sha256 = backup.seal(archive_path, key_path, db_dump, roles_sql, binding)
        restored = restore.verify_restore(
            archive_path, key_path, binding,
            expected_snapshot=pre_snapshot, expected_acls=pre_acls,
            require_login=False, require_connect=False,
        )
    checks['full_backup_restored'] = restored['verified']
    checks['roles_restored'] = restored['roles_restored']
    checks['ownership_and_acls_restored'] = restored['ownership_and_acls_restored']
    checks['post_restore_invalidation_verified'] = restored.get('post_restore_invalidation_verified') is True
    if not checks['post_restore_invalidation_verified']:
        raise ValueError('Restore verification did not prove post-restore security invalidation')

    now_iso = datetime.now(timezone.utc).isoformat()
    snap_file_sha = write_private_json(ledger.directory, 'pre-snapshot.json', pre_snapshot)
    ledger.write('preflight', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'endpoint_host': 'ep-rehearsal.test.aws.neon.tech',
        'expected_migrations': manifest['expected_migrations'],
        'missing_migrations': missing, 'recorded_at': now_iso,
    })
    ledger.write('backup', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'archive_name': 'rehearsal-pre.dump.gpg', 'archive_sha256': archive_sha256,
        'restore_verified': True, 'post_restore_invalidation_verified': True,
        'pre_snapshot_sha256': pre_snapshot['snapshot_sha256'],
        'pre_snapshot_file_sha256': snap_file_sha, 'recorded_at': now_iso,
    })

    # 3. Fault injection: failed migration & partial grant drift
    try:
        apply_bad_migration()
        raise AssertionError('Expected injected migration failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                               allow_canary=False, session_app_name=session_app_name)
        restore.compare_snapshots(pre_snapshot, restore.capture_snapshot(exec_sql))
        checks['failed_migration_verified'] = True

    inject_grant_drift()
    try:
        restore.verify_roles_and_acls(exec_sql, require_login=False, require_connect=False)
        raise AssertionError('Expected partial grant drift to fail verification')
    except ValueError:
        checks['partial_grant_drift_verified'] = True
    finally:
        repair_grant_drift()

    # 4. Apply ONLY the missing incremental migration & verify preservation
    apply_missing_migration()
    expected_after = list(manifest['expected_migrations']) + missing
    preserved = restore.verify_preservation(
        pre_snapshot, exec_sql, manifest['expected_migrations'], expected_after,
        require_login=False, require_connect=False,
    )
    checks['original_rows_preserved'] = preserved['preserved']
    checks['sequences_preserved'] = preserved['snapshot']['sequences'] == pre_snapshot['sequences']
    checks['runtime_privileges_verified'] = all(preserved['acls']['checks'].values())
    ledger.write('migrate', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'applied_migrations': missing, 'migrations_after': expected_after,
        'post_snapshot_sha256': preserved['snapshot']['snapshot_sha256'],
        'preserved': True, 'recorded_at': now_iso,
    })

    # 5. Fault injections: deployment failure & unknown provider outcome
    ok_smoke = _make_rehearsal_smoke(render)
    for fail_mode, check_name in (('deploy', 'failed_deployment_verified'),
                                  ('unknown_outcome', 'unknown_provider_outcome_verified')):
        render.fail_mode = fail_mode
        try:
            release.cmd_deploy(ledger, manifest, commitment, contract, render=render,
                               exec_sql=exec_sql, session_app_name=session_app_name,
                               smoke_factory=ok_smoke)
            raise AssertionError(f'Expected {fail_mode} failure')
        except ValueError:
            barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                                   allow_canary=False, session_app_name=session_app_name)
            checks[check_name] = True
    render.fail_mode = None

    # 6. Deploy candidate into server-side canary mode + readiness & acceptance failures
    release.cmd_deploy(ledger, manifest, commitment, contract, render=render,
                       exec_sql=exec_sql, session_app_name=session_app_name,
                       smoke_factory=ok_smoke)
    if render.env.get('MaintenanceBarrier__Mode') != 'canary':
        raise ValueError('Server-side canary barrier env was not applied before deploy')

    class _FailReadiness:
        def __init__(self, origin): pass
        def wait_ready(self, **kwargs): raise ValueError('Injected /health/ready 503 failure')

    try:
        release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                           exec_sql=exec_sql, session_app_name=session_app_name, smoke_factory=_FailReadiness)
        raise AssertionError('Expected readiness failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                               allow_canary=False, session_app_name=session_app_name)
        checks['failed_readiness_verified'] = True

    barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest,
                                deploy_id='dep-reh001', session_app_name=session_app_name,
                                smoke_factory=ok_smoke)

    try:
        release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                           exec_sql=exec_sql, session_app_name=session_app_name,
                           smoke_factory=ok_smoke, canary_probe=lambda o, c: (_ for _ in ()).throw(ValueError('bad')))
        raise AssertionError('Expected acceptance failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest,
                               allow_canary=False, session_app_name=session_app_name)
        try:
            release.cmd_complete(ledger, manifest, commitment, contract, render=render,
                                 exec_sql=exec_sql, session_app_name=session_app_name, smoke_factory=ok_smoke)
            raise AssertionError('Complete must fail when acceptance failed')
        except ValueError:
            checks['failed_acceptance_verified'] = True

    # 7. Scoped canary passes (including real canary audit write) & completes cleanly
    barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest,
                                deploy_id='dep-reh001', session_app_name=session_app_name,
                                smoke_factory=ok_smoke)

    def _ok_canary(origin, ctr):
        barrier.validate_canary_request(
            ctr, account=ctr['canary_accounts'][0],
            ticket_id=ctr['canary_ticket_ids'][0], operation=ctr['allowed_canary_operations'][0],
        )
        for bad in (
            dict(account='ordinary@goldtech.example', ticket_id=ctr['canary_ticket_ids'][0], operation=ctr['allowed_canary_operations'][0]),
            dict(account=ctr['canary_accounts'][0], ticket_id='99999999-9999-4999-8999-999999999999', operation=ctr['allowed_canary_operations'][0]),
            dict(account=ctr['canary_accounts'][0], ticket_id=ctr['canary_ticket_ids'][0], operation='read_rma'),
        ):
            try:
                barrier.validate_canary_request(ctr, **bad)
                raise AssertionError('Out-of-scope canary request should have failed')
            except ValueError:
                pass
        if event_recorder is not None:
            event_recorder[0](ctr['canary_ticket_ids'][0], 'CanaryWorkLog', 'Designated synthetic canary write')
        else:
            exec_sql(f"""
                INSERT INTO public."Events" ("Id", "TicketId", "ActorId", "Action", "Text")
                VALUES (98, '{ctr["canary_ticket_ids"][0]}', '10000000-0000-4000-8000-000000000001',
                        'CanaryWorkLog', 'Designated synthetic canary write');
            """)

    release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                       exec_sql=exec_sql, session_app_name=session_app_name,
                       smoke_factory=ok_smoke, canary_probe=_ok_canary)
    release.cmd_complete(ledger, manifest, commitment, contract, render=render,
                         exec_sql=exec_sql, session_app_name=session_app_name, smoke_factory=ok_smoke)
    if 'MaintenanceBarrier__Mode' in render.env:
        raise ValueError('MaintenanceBarrier env was not removed after release completion')
    checks['scoped_canary_verified'] = True

    # 8. Forward recovery preserves post-cutover record & rejects incompatible rollback/Down
    if event_recorder is not None:
        post_event_id = event_recorder[0](
            contract['canary_ticket_ids'][0], 'PostCutoverCanary', 'Must survive forward recovery',
        )
    else:
        exec_sql(f"""
            INSERT INTO public."Events" ("Id", "TicketId", "ActorId", "Action", "Text")
            VALUES (99, '{contract["canary_ticket_ids"][0]}', '10000000-0000-4000-8000-000000000001',
                    'PostCutoverCanary', 'Must survive forward recovery');
        """)
        post_event_id = 99
    for forbidden in ({'recovery_image': manifest['current_image']}, {'allow_down_migration': True},
                      {'prior_backup_is_zero_loss': True}):
        bad_plan = recovery_plan | forbidden
        bad_manifest = manifest | {
            'recovery_plan_sha256': hashlib.sha256(release.RECOVERY_PREFIX + canonical(bad_plan)).hexdigest(),
        }
        try:
            release.validate_recovery_plan(bad_plan, bad_manifest)
            raise AssertionError('Forbidden recovery plan should have failed')
        except ValueError:
            pass
    rec = release.cmd_recover(
        ledger, manifest, commitment, contract, recovery_plan,
        render=render, exec_sql=exec_sql, session_app_name=session_app_name,
        image_verifier=lambda img, sha: recovery_plan['recovery_config_digest'],
        smoke_factory=ok_smoke,
    )
    post_cutover_count = (
        event_recorder[1](post_event_id) if event_recorder is not None
        else int(exec_sql('SELECT count(*) FROM public."Events" WHERE "Id" = 99;'))
    )
    if not (rec['recovery_verified'] and not rec['prior_backup_is_zero_loss'] and post_cutover_count == 1):
        raise ValueError('Forward recovery failed to preserve post-cutover record')
    checks['forward_recovery_verified'] = True

    proof = {
        'lane': 'populated-disposable',
        'mode': mode,
        'executed_image': executed_image,
        'source_sha': manifest['source_sha'],
        'candidate_image': manifest['candidate_image'],
        'image_config_digest': manifest['image_config_digest'],
        'target_sha256': preflight.target_digest(manifest),
        'expected_migrations_sha256': hashlib.sha256(canonical(manifest['expected_migrations'])).hexdigest(),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'recovery_plan_sha256': manifest['recovery_plan_sha256'],
        'archive_sha256': archive_sha256,
        'pre_snapshot_sha256': pre_snapshot['snapshot_sha256'],
        'post_snapshot_sha256': preserved['snapshot']['snapshot_sha256'],
        'table_count': len(pre_snapshot['tables']),
        'created_at': datetime.now(timezone.utc).isoformat(),
    } | checks
    ledger.write('populated-rehearsal', proof)
    return proof


def run_local_pg18_rehearsal(ledger, manifest, contract, recovery_plan):
    """Run complete end-to-end populated rehearsal on isolated local PostgreSQL 18 containers."""
    container_id, label, nonce = None, None, None
    session_app_name = 'goldtech-populated-' + secrets.token_hex(16)
    try:
        container_id, label, nonce = _start_local_pg18(seed_marker=expected_seed_marker(manifest))
        exec_sql = lambda q: restore._container_sql(
            container_id, q, user=restore.OWNER, database=restore.DATABASE, app_name=session_app_name,
        )

        def dump_fn():
            db_dump = restore._docker_run(
                ['docker', 'exec', container_id, 'pg_dump', '--format=custom', '--blobs',
                 '-U', restore.OWNER, '-d', restore.DATABASE],
                'Capture local rehearsal pg_dump',
            )
            roles_sql = restore._docker_run(
                ['docker', 'exec', container_id, 'pg_dumpall', '--roles-only', '--no-role-passwords',
                 '-U', 'postgres'],
                'Capture local rehearsal roles.sql',
            )
            return db_dump, roles_sql

        def runtime_connect_probe():
            res = subprocess.run(
                ['docker', 'exec', container_id, 'psql', '-XqAt', '-U', restore.RUNTIME,
                 '-d', restore.DATABASE, '-c', 'SELECT 1;'],
                capture_output=True, timeout=15,
            )
            return res.returncode == 0

        return _run_rehearsal_pipeline(
            ledger, manifest, contract, recovery_plan,
            mode='local-pg18', executed_image='local-pg18-sql',
            exec_sql=exec_sql, dump_fn=dump_fn,
            runtime_connect_probe=runtime_connect_probe,
            apply_missing_migration=lambda: exec_sql(_MISSING_MIGRATION_SQL + _GRANTS_SQL),
            apply_bad_migration=lambda: exec_sql('BEGIN; ALTER TABLE public."Tickets" ADD COLUMN "BadCol" text; SELECT 1/0; COMMIT;'),
            inject_grant_drift=lambda: exec_sql('GRANT DELETE ON public."Events" TO goldtech_runtime;'),
            repair_grant_drift=lambda: exec_sql('REVOKE DELETE ON public."Events" FROM goldtech_runtime;'),
            session_app_name=session_app_name,
        )
    finally:
        _cleanup_container(container_id, label, nonce)


def run_neon_branch_rehearsal(ledger, manifest, contract, recovery_plan, *,
                              branch, expected_host, owner_env, runtime_password,
                              migrate_runner=None, capturer=backup._capture_database):
    """Run populated rehearsal on an expiring disposable Neon child branch."""
    validate_disposable_neon_branch(branch, manifest)
    if owner_env.get('PGHOST') != expected_host:
        raise ValueError('Disposable Neon rehearsal PGHOST does not match branch direct endpoint')
    missing_migrations = release.compute_missing_migrations(
        manifest['expected_migrations'], release.repo_migrations(release.ROOT),
    )
    if not missing_migrations:
        raise ValueError('Candidate release has no missing migrations to rehearse')
    canary_account = contract['canary_accounts'][0]
    if not re.fullmatch(r'[A-Za-z0-9._+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}', canary_account):
        raise ValueError('Invalid canary account email for Neon rehearsal')
    session_app_name = 'goldtech-populated-' + secrets.token_hex(16)
    exec_sql = release._owner_sql_runner(owner_env, session_app_name=session_app_name)
    runtime_env = owner_env | {'PGUSER': restore.RUNTIME, 'PGPASSWORD': runtime_password}

    def runtime_connect_probe():
        binaries = backup._postgres_tools()
        env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | runtime_env
        res = subprocess.run([binaries['psql'], '-XqAt', '-c', 'SELECT 1;'], env=env, capture_output=True, timeout=20)
        return res.returncode == 0

    def apply_bad_migration():
        try:
            exec_sql('BEGIN; ALTER TABLE public."Tickets" ADD COLUMN "BadCol" text; SELECT 1/0; COMMIT;')
        except subprocess.SubprocessError:
            raise ValueError('Injected Neon migration failure') from None

    def apply_missing_migration():
        if migrate_runner is not None:
            migrate_runner(manifest['candidate_image'], owner_env)
        else:
            release._apply_ef_migration(manifest['candidate_image'], owner_env)

    def insert_event(ticket_id, action, text):
        if not re.fullmatch(r'[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}', ticket_id):
            raise ValueError('Invalid canary ticket ID for Neon rehearsal')
        if not re.fullmatch(r'[A-Za-z0-9_]+', action) or "'" in text:
            raise ValueError('Invalid canary event fields for Neon rehearsal')
        actor_id = exec_sql(
            'SELECT "Id"::text FROM public."AspNetUsers" '
            f'WHERE "NormalizedUserName" = upper(\'{canary_account}\') '
            f'OR "NormalizedEmail" = upper(\'{canary_account}\') LIMIT 1;'
        ).strip()
        if not re.fullmatch(r'[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}', actor_id):
            raise ValueError('Canary account not found in Neon rehearsal database')
        inserted = exec_sql(
            'WITH ins AS (INSERT INTO public."Events" ("TicketId", "ActorId", "Action", "Text", "At") '
            f'VALUES (\'{ticket_id}\', \'{actor_id}\', \'{action}\', \'{text}\', NOW()) '
            'RETURNING "Id") SELECT "Id" FROM ins;'
        )
        return int(inserted)

    def count_event(event_id):
        return int(exec_sql(f'SELECT count(*) FROM public."Events" WHERE "Id" = {int(event_id)};'))

    with barrier.db_advisory_lock(owner_env, session_app_name=session_app_name):
        return _run_rehearsal_pipeline(
            ledger, manifest, contract, recovery_plan,
            mode='neon-branch', executed_image=manifest['candidate_image'],
            exec_sql=exec_sql, dump_fn=lambda: capturer(owner_env),
            runtime_connect_probe=runtime_connect_probe,
            apply_missing_migration=apply_missing_migration,
            apply_bad_migration=apply_bad_migration,
            inject_grant_drift=lambda: exec_sql('GRANT DELETE ON public."Events" TO goldtech_runtime;'),
            repair_grant_drift=lambda: exec_sql('REVOKE DELETE ON public."Events" FROM goldtech_runtime;'),
            session_app_name=session_app_name,
            missing_migrations=missing_migrations,
            event_recorder=(insert_event, count_event),
        )


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description='Populated incremental release rehearsal harness')
    parser.add_argument('--mode', choices=['local-pg18', 'neon-branch'], default='local-pg18')
    parser.add_argument('--state-root', required=True, type=Path)
    parser.add_argument('--release', required=True)
    parser.add_argument('--key', required=True, type=Path)
    parser.add_argument('--manifest', required=True, type=Path)
    parser.add_argument('--barrier-contract', required=True, type=Path)
    parser.add_argument('--recovery-plan', required=True, type=Path)
    parser.add_argument('--branch', help='Expiring disposable Neon child branch ID for neon-branch mode')
    args = parser.parse_args()
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,80}', args.release):
        parser.error('Invalid local release directory name')
    try:
        root = private_directory(args.state_root)
        ledger = Ledger(root / args.release, args.key)
        if ledger.directory.resolve().is_relative_to(release.ROOT):
            raise ValueError('Keep rehearsal evidence outside the repository')
        manifest, _ = preflight.read_manifest(args.manifest)
        contract, _ = barrier.read_contract(args.barrier_contract)
        recovery_plan, _ = release.read_recovery_plan(args.recovery_plan, manifest)
        with ledger.lock():
            if args.mode == 'local-pg18':
                proof = run_local_pg18_rehearsal(ledger, manifest, contract, recovery_plan)
            else:
                if not args.branch or not re.fullmatch(r'br-[a-z0-9-]+', args.branch):
                    raise ValueError('Supply a valid --branch ID for disposable Neon rehearsal mode')
                neon_token = os.environ['NEON_API_KEY']
                branch = release.request(
                    f'https://console.neon.tech/api/v2/projects/{manifest["project"]}/branches/{args.branch}',
                    neon_token,
                )['branch']
                expected_host = resolve_neon_branch_endpoint(manifest['project'], args.branch, neon_token)
                owner_env = {
                    'PGHOST': os.environ['GOLDTECH_REHEARSAL_PGHOST'], 'PGPORT': '5432',
                    'PGDATABASE': manifest['database'], 'PGUSER': restore.OWNER,
                    'PGPASSWORD': os.environ['GOLDTECH_REHEARSAL_PGPASSWORD'],
                    'PGSSLMODE': 'verify-full', 'PGSSLROOTCERT': 'system',
                    'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable',
                }
                proof = run_neon_branch_rehearsal(
                    ledger, manifest, contract, recovery_plan,
                    branch=branch, expected_host=expected_host, owner_env=owner_env,
                    runtime_password=os.environ['GOLDTECH_REHEARSAL_RUNTIME_PASSWORD'],
                )
            with backup.open_private_input(ledger.directory / 'populated-rehearsal.json') as file:
                artifact_sha = hashlib.sha256(file.read()).hexdigest()
        print(json.dumps({'mode': args.mode, 'rehearsal_sha256': artifact_sha, 'proof': proof}, sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError) as error:
        diagnosis = f' {error}' if isinstance(error, ValueError) else ''
        print(f'populated-rehearsal stopped ({type(error).__name__}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
