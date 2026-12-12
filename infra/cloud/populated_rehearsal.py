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
from infra.cloud.populated_rehearsal_sql import (
    BASELINE_MIGRATIONS,
    GRANTS_SQL as _GRANTS_SQL,
    MISSING_MIGRATION,
    MISSING_MIGRATION_SQL as _MISSING_MIGRATION_SQL,
    POPULATE_SCHEMA_SQL as _POPULATE_SCHEMA_SQL,
)


class _SimulatedRender:
    def __init__(self, manifest):
        self.service_id = manifest['service']
        self.origin = 'https://synthetic-rehearsal.onrender.com'
        self.suspended = 'not_suspended'
        self.image = manifest['current_image']
        self.deploy_id = manifest['current_deploy']
        self.fail_deploy = False

    def service(self, service_id):
        assert service_id == self.service_id
        return {'id': self.service_id, 'suspended': self.suspended, 'imagePath': self.image}, self.origin

    def environment(self, service_id):
        return {'ASPNETCORE_ENVIRONMENT': 'Staging', 'Ai__Enabled': 'false'}

    def set_suspended(self, service_id, flag):
        self.suspended = 'suspended' if flag else 'not_suspended'

    def deploy(self, service_id, image, settings, ledger, phase):
        if self.fail_deploy:
            raise ValueError('Injected Render deployment failure')
        self.image = image
        self.suspended = 'not_suspended'
        self.deploy_id = 'dep-reh001' if phase == 'populated' else 'dep-rec001'
        return self.deploy_id


def validate_disposable_neon_branch(branch, manifest):
    """Ensure Neon rehearsal targets ONLY an expiring disposable child branch, never staging/parent."""
    if (not isinstance(branch, dict)
            or branch.get('id') in (None, manifest['branch'], manifest['parent_branch'])
            or not re.fullmatch(r'br-[a-z0-9-]+', str(branch.get('id', '')))
            or branch.get('parent_id') != manifest['branch']
            or branch.get('default') is not False
            or branch.get('current_state') != 'ready'
            or not str(branch.get('name', '')).startswith('goldtech-populated-rehearsal-')
            or not isinstance(branch.get('expires_at'), str)):
        raise ValueError('Disposable Neon rehearsal branch does not satisfy isolation policy')
    if datetime.fromisoformat(branch['expires_at'].replace('Z', '+00:00')) <= datetime.now(timezone.utc):
        raise ValueError('Disposable Neon rehearsal branch is already expired')


def _start_local_pg18():
    nonce = secrets.token_hex(16)
    name = 'goldtech-populated-rehearsal-' + nonce
    label = 'org.goldtech.populated-rehearsal'
    created = restore._docker_run(
        ['docker', 'create', '--name', name, '--label', f'{label}={nonce}',
         '--network', 'none', '-e', 'POSTGRES_HOST_AUTH_METHOD=trust', restore.POSTGRES],
        'Create isolated rehearsal source container',
    ).decode('ascii').strip()
    if not re.fullmatch(r'[0-9a-f]{64}', created):
        raise ValueError('Rehearsal container returned an invalid ID')
    restore._docker_run(['docker', 'start', created], 'Start rehearsal source container')
    restore._docker_run(
        ['docker', 'exec', created, 'sh', '-ec',
         'for i in $(seq 1 30); do pg_isready -h 127.0.0.1 -U postgres >/dev/null && exit 0; sleep 1; done; exit 1'],
        'Wait for rehearsal source PostgreSQL readiness',
    )
    restore._docker_run(
        ['docker', 'exec', '-i', created, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres'],
        'Create rehearsal owner role and database',
        data=(
            f'CREATE ROLE {restore.OWNER} LOGIN INHERIT CREATEDB CREATEROLE NOSUPERUSER NOREPLICATION NOBYPASSRLS;\n'
            f'GRANT pg_signal_backend TO {restore.OWNER};\n'
            f'CREATE DATABASE {restore.DATABASE} OWNER {restore.OWNER};\n'
        ).encode('utf-8'),
    )
    restore._docker_run(
        ['docker', 'exec', '-i', created, 'psql', '-Xq', '-v', 'ON_ERROR_STOP=1',
         '-U', restore.OWNER, '-d', restore.DATABASE],
        'Create runtime role and populate realistic pre-migration rehearsal dataset',
        data=(
            f'CREATE ROLE {restore.RUNTIME} LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;\n'
            f'REVOKE CONNECT, TEMPORARY ON DATABASE {restore.DATABASE} FROM PUBLIC;\n'
            f'GRANT CONNECT ON DATABASE {restore.DATABASE} TO {restore.RUNTIME};\n'
            + _POPULATE_SCHEMA_SQL + _GRANTS_SQL
        ).encode('utf-8'),
    )
    return created, label, nonce


def _run_rehearsal_pipeline(ledger, manifest, contract, recovery_plan, *,
                            exec_sql, dump_fn, runtime_connect_probe,
                            apply_missing_migration, apply_bad_migration):
    commitment = preflight.validate_manifest(manifest)
    release.validate_recovery_plan(recovery_plan, manifest)
    if barrier.contract_digest(contract) != manifest['barrier_contract_sha256']:
        raise ValueError('Barrier contract mismatch in rehearsal')
    render = _SimulatedRender(manifest)
    checks = {name: False for name in preflight.REHEARSAL_CHECKS}

    # 1. Pre-migration check & engage maintenance barrier
    pre_acls_open = restore.verify_roles_and_acls(exec_sql, require_login=True, require_connect=True)
    assert pre_acls_open['checks']['runtime_attributes_ok']
    barrier.engage_barrier(ledger, render, exec_sql, contract, manifest)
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

    # Seed preflight & backup checkpoints for release fault-injection exercises
    now_iso = datetime.now(timezone.utc).isoformat()
    ledger.write('preflight', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'expected_migrations': manifest['expected_migrations'],
        'missing_migrations': [MISSING_MIGRATION], 'recorded_at': now_iso,
    })
    ledger.write('backup', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'archive_name': 'rehearsal-pre.dump.gpg', 'archive_sha256': archive_sha256,
        'restore_verified': True, 'pre_snapshot': pre_snapshot, 'recorded_at': now_iso,
    })

    # 3. Fault injection: failed migration keeps barrier engaged and data untouched
    try:
        apply_bad_migration()
        raise AssertionError('Expected injected migration failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
        still_same = restore.capture_snapshot(exec_sql)
        restore.compare_snapshots(pre_snapshot, still_same)
        checks['failed_migration_verified'] = True

    # 4. Apply ONLY the missing incremental migration & verify full data/sequence/ACL preservation
    apply_missing_migration()
    expected_after = list(manifest['expected_migrations']) + [MISSING_MIGRATION]
    preserved = restore.verify_preservation(
        pre_snapshot, exec_sql, manifest['expected_migrations'], expected_after,
        require_login=False, require_connect=False,
    )
    checks['original_rows_preserved'] = preserved['preserved']
    checks['sequences_preserved'] = preserved['snapshot']['sequences'] == pre_snapshot['sequences']
    checks['runtime_privileges_verified'] = all(preserved['acls']['checks'].values())
    ledger.write('migrate', {
        'commitment': commitment, 'target_sha256': preflight.target_digest(manifest),
        'applied_migrations': [MISSING_MIGRATION], 'migrations_after': expected_after,
        'post_snapshot_sha256': preserved['snapshot']['snapshot_sha256'],
        'preserved': True, 'recorded_at': now_iso,
    })

    # 5. Fault injection: deployment failure re-engages barrier
    render.fail_deploy = True
    try:
        release.cmd_deploy(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
        raise AssertionError('Expected deployment failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
        checks['failed_deployment_verified'] = True
    render.fail_deploy = False

    # 6. Deploy candidate into scoped canary window + fault injection for readiness & acceptance
    release.cmd_deploy(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)

    class _FailReadiness:
        def __init__(self, origin): pass
        def edge(self): raise ValueError('Injected /health/ready 503 failure')

    try:
        release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                           exec_sql=exec_sql, smoke_factory=_FailReadiness)
        raise AssertionError('Expected readiness failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
        checks['failed_readiness_verified'] = True

    # Re-enter canary, fail acceptance probe, ensure complete refuses
    barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest, deploy_id='dep-reh001')

    class _OkEdge:
        def __init__(self, origin): pass
        def edge(self): pass

    def _fail_canary(origin, ctr):
        raise ValueError('Injected post-deploy acceptance failure')

    try:
        release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                           exec_sql=exec_sql, smoke_factory=_OkEdge, canary_probe=_fail_canary)
        raise AssertionError('Expected acceptance failure')
    except ValueError:
        barrier.verify_barrier(ledger, render, exec_sql, contract, manifest, allow_canary=False)
        try:
            release.cmd_complete(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
            raise AssertionError('Complete must fail when acceptance failed')
        except ValueError:
            checks['failed_acceptance_verified'] = True

    # 7. Scoped canary verification passes (and rejects out-of-scope account/ticket/operation)
    barrier.enter_canary_window(ledger, render, exec_sql, contract, manifest, deploy_id='dep-reh001')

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

    release.cmd_verify(ledger, manifest, commitment, contract, render=render,
                       exec_sql=exec_sql, smoke_factory=_OkEdge, canary_probe=_ok_canary)
    release.cmd_complete(ledger, manifest, commitment, contract, render=render, exec_sql=exec_sql)
    checks['scoped_canary_verified'] = True

    # 8. Forward recovery verification: simulate post-cutover record, reject old image & Down, succeed compatible recovery
    exec_sql("""
        INSERT INTO public."Events" ("Id", "TicketId", "ActorId", "Action", "Text")
        VALUES (99, '11111111-1111-4111-8111-111111111111', '10000000-0000-4000-8000-000000000001',
                'PostCutoverCanary', 'Must survive forward recovery');
    """)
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
        render=render, exec_sql=exec_sql,
        image_verifier=lambda img, sha: recovery_plan['recovery_config_digest'],
        smoke_factory=_OkEdge,
    )
    post_cutover_count = int(exec_sql('SELECT count(*) FROM public."Events" WHERE "Id" = 99;'))
    if not (rec['recovery_verified'] and not rec['prior_backup_is_zero_loss'] and post_cutover_count == 1):
        raise ValueError('Forward recovery failed to preserve post-cutover record')
    checks['forward_recovery_verified'] = True

    proof = {
        'lane': 'populated-disposable',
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


def _cleanup_container(container_id, label, nonce):
    if container_id is None and label and nonce:
        try:
            matches = restore._docker_run(
                ['docker', 'ps', '-aq', '--no-trunc', '--filter', f'label={label}={nonce}'],
                'Find rehearsal container',
            ).decode('ascii').splitlines()
            if len(matches) == 1 and re.fullmatch(r'[0-9a-f]{64}', matches[0]):
                container_id = matches[0]
        except ValueError:
            pass
    if container_id is not None:
        restore._docker_run(['docker', 'rm', '-fv', container_id], 'Remove rehearsal source container')


def run_local_pg18_rehearsal(ledger, manifest, contract, recovery_plan):
    """Run complete end-to-end populated rehearsal on isolated local PostgreSQL 18 containers."""
    container_id, label, nonce = None, None, None
    try:
        container_id, label, nonce = _start_local_pg18()
        exec_sql = lambda q: restore._container_sql(container_id, q, user=restore.OWNER, database=restore.DATABASE)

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

        def apply_bad_migration():
            exec_sql('BEGIN; ALTER TABLE public."Tickets" ADD COLUMN "BadCol" text; SELECT 1/0; COMMIT;')

        def apply_missing_migration():
            exec_sql(_MISSING_MIGRATION_SQL + _GRANTS_SQL)

        return _run_rehearsal_pipeline(
            ledger, manifest, contract, recovery_plan,
            exec_sql=exec_sql, dump_fn=dump_fn,
            runtime_connect_probe=runtime_connect_probe,
            apply_missing_migration=apply_missing_migration,
            apply_bad_migration=apply_bad_migration,
        )
    finally:
        _cleanup_container(container_id, label, nonce)


def run_neon_branch_rehearsal(ledger, manifest, contract, recovery_plan, *,
                              branch, owner_env, runtime_password,
                              migrate_runner=None, capturer=backup._capture_database):
    """Run populated rehearsal on an expiring disposable Neon child branch."""
    validate_disposable_neon_branch(branch, manifest)
    exec_sql = release._owner_sql_runner(owner_env)
    runtime_env = owner_env | {'PGUSER': restore.RUNTIME, 'PGPASSWORD': runtime_password}

    def runtime_connect_probe():
        binaries = backup._postgres_tools()
        env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | runtime_env
        res = subprocess.run(
            [binaries['psql'], '-XqAt', '-c', 'SELECT 1;'],
            env=env, capture_output=True, timeout=20,
        )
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

    return _run_rehearsal_pipeline(
        ledger, manifest, contract, recovery_plan,
        exec_sql=exec_sql, dump_fn=lambda: capturer(owner_env),
        runtime_connect_probe=runtime_connect_probe,
        apply_missing_migration=apply_missing_migration,
        apply_bad_migration=apply_bad_migration,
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
    try:
        root = private_directory(args.state_root)
        ledger = Ledger(root / args.release, args.key)
        manifest, _ = preflight.read_manifest(args.manifest)
        contract, _ = barrier.read_contract(args.barrier_contract)
        recovery_plan, _ = release.read_recovery_plan(args.recovery_plan, manifest)
        if args.mode == 'local-pg18':
            proof = run_local_pg18_rehearsal(ledger, manifest, contract, recovery_plan)
        else:
            if not args.branch:
                raise ValueError('Supply --branch for disposable Neon rehearsal mode')
            neon_token = os.environ['NEON_API_KEY']
            branch = release.request(
                f'https://console.neon.tech/api/v2/projects/{manifest["project"]}/branches/{args.branch}',
                neon_token,
            )['branch']
            owner_env = {
                'PGHOST': os.environ['GOLDTECH_REHEARSAL_PGHOST'], 'PGPORT': '5432',
                'PGDATABASE': manifest['database'], 'PGUSER': restore.OWNER,
                'PGPASSWORD': os.environ['GOLDTECH_REHEARSAL_PGPASSWORD'],
                'PGSSLMODE': 'verify-full', 'PGSSLROOTCERT': 'system',
                'PGCHANNELBINDING': 'require', 'PGGSSENCMODE': 'disable',
            }
            proof = run_neon_branch_rehearsal(
                ledger, manifest, contract, recovery_plan,
                branch=branch, owner_env=owner_env,
                runtime_password=os.environ['GOLDTECH_REHEARSAL_RUNTIME_PASSWORD'],
            )
        artifact_sha = hashlib.sha256((ledger.directory / 'populated-rehearsal.json').read_bytes()).hexdigest()
        print(json.dumps({'mode': args.mode, 'rehearsal_sha256': artifact_sha, 'proof': proof}, sort_keys=True))
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError) as error:
        diagnosis = f' {error}' if isinstance(error, ValueError) else ''
        print(f'populated-rehearsal stopped ({type(error).__name__}).{diagnosis}', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
