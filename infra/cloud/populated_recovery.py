"""Recovery-plan, scan-report, snapshot-file, and provider-inventory helpers."""
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import urllib.parse

from infra.cloud import populated_backup as backup
from infra.cloud import populated_preflight as preflight
from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.registry_release import DIGEST, REGISTRY
from infra.cloud.release import REPO, request
from infra.cloud.render_release import Smoke, validate_ingress_headers

MIGRATION_APP_NAME_RE = re.compile(r'^goldtech-mig-[0-9a-f]{32}$')
_OPERATION_RE = re.compile(r'^[a-z0-9][a-z0-9._-]{0,63}$')

RECOVERY_PREFIX = b'goldtech-populated-recovery-v1\0'
RECOVERY_FIELDS = frozenset({
    'version', 'target_sha256', 'mode', 'incompatible_image',
    'recovery_image', 'recovery_config_digest', 'forward_fix_sha',
    'prior_backup_is_zero_loss', 'allow_down_migration',
    'preserve_migrated_data', 'preserve_post_cutover_records',
    'schema_compatible',
})


def expected_seed_marker(manifest):
    return f"goldtech-neon-synthetic-v1/{manifest['project']}/{manifest['branch']}/{manifest['database']}"


def validate_recovery_plan(plan, manifest):
    """Validate explicit forward/compatible-image recovery plan; reject Down/old-image rollback."""
    preflight.validate_manifest(manifest)
    if not isinstance(plan, dict) or set(plan) != RECOVERY_FIELDS:
        raise ValueError('Require the exact populated-release recovery plan fields')
    if (type(plan['version']) is not int or plan['version'] != 1
            or plan['target_sha256'] != preflight.target_digest(manifest)
            or plan['mode'] not in ('compatible-image', 'forward-fix')
            or plan['incompatible_image'] != manifest['current_image']
            or plan['prior_backup_is_zero_loss'] is not False
            or plan['allow_down_migration'] is not False
            or plan['preserve_migrated_data'] is not True
            or plan['preserve_post_cutover_records'] is not True
            or plan['schema_compatible'] is not True):
        raise ValueError('Recovery plan violates forward-only or zero-loss safety policy')
    if not (isinstance(plan['recovery_image'], str)
            and re.fullmatch(re.escape(REGISTRY) + '@' + DIGEST, plan['recovery_image'])):
        raise ValueError('Recovery image must be a pinned GHCR digest')
    if plan['recovery_image'] == manifest['current_image']:
        raise ValueError('Refusing recovery to the schema-incompatible pre-migration image')
    if not (isinstance(plan['recovery_config_digest'], str)
            and re.fullmatch(DIGEST, plan['recovery_config_digest'])):
        raise ValueError('Invalid recovery image config digest')
    if plan['mode'] == 'forward-fix':
        if not (isinstance(plan['forward_fix_sha'], str)
                and re.fullmatch(r'[0-9a-f]{40}', plan['forward_fix_sha'])):
            raise ValueError('Forward-fix recovery requires an exact reviewed commit SHA')
    elif plan['forward_fix_sha'] is not None:
        raise ValueError('compatible-image recovery must leave forward_fix_sha null')
    digest = hashlib.sha256(RECOVERY_PREFIX + canonical(plan)).hexdigest()
    if digest != manifest['recovery_plan_sha256']:
        raise ValueError('Recovery plan digest does not match the approved manifest')
    return digest


def read_recovery_plan(path, manifest):
    with backup.open_private_input(Path(path)) as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError('Recovery plan is too large')
    plan = json.loads(raw, object_pairs_hook=unique_fields)
    return plan, validate_recovery_plan(plan, manifest)


def validate_scan_file(path, expected_sha256, *, image=None):
    with backup.open_private_input(Path(path)) as file:
        raw = file.read(4 * 1024 * 1024 + 1)
    if len(raw) > 4 * 1024 * 1024:
        raise ValueError('Security scan report exceeds size limit')
    if hashlib.sha256(raw).hexdigest() != expected_sha256:
        raise ValueError('Security scan report digest does not match the approved manifest')
    report = json.loads(raw)
    if (not isinstance(report, dict) or report.get('SchemaVersion') != 2
            or not isinstance(report.get('Results'), list) or not report['Results']):
        raise ValueError('Security scan report has no valid Trivy results')
    if image is not None:
        metadata = report.get('Metadata')
        digests = metadata.get('RepoDigests') if isinstance(metadata, dict) else None
        if not isinstance(digests, list) or image not in digests:
            raise ValueError('Image scan report is not bound to the candidate image digest')
    for group in report['Results']:
        if (not isinstance(group, dict) or not isinstance(group.get('Target'), str) or not group['Target']
                or not isinstance(group.get('Secrets', []), list)
                or not isinstance(group.get('Vulnerabilities', []), list)):
            raise ValueError('Malformed Trivy result group')
        if group.get('Secrets'):
            raise ValueError('Release-blocking secret finding in Trivy report')
        for vuln in group.get('Vulnerabilities', []):
            if not isinstance(vuln, dict) or vuln.get('Severity') not in ('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL'):
                raise ValueError('Malformed Trivy vulnerability finding')
            if vuln['Severity'] in ('HIGH', 'CRITICAL'):
                raise ValueError('Release-blocking HIGH/CRITICAL vulnerability in Trivy report')


def write_private_json(directory, name, payload):
    raw = canonical(payload)
    digest = hashlib.sha256(raw).hexdigest()
    with tempfile.NamedTemporaryFile(dir=directory, delete=False) as temp:
        path = Path(temp.name)
        try:
            os.fchmod(temp.fileno(), 0o600)
            temp.write(raw)
            temp.flush()
            os.fsync(temp.fileno())
            os.replace(path, Path(directory) / name)
        finally:
            path.unlink(missing_ok=True)
    return digest


def read_private_json(directory, name, expected_sha256):
    with backup.open_private_input(Path(directory) / name) as file:
        raw = file.read(4 * 1024 * 1024 + 1)
    if len(raw) > 4 * 1024 * 1024:
        raise ValueError(f'Private snapshot file {name} exceeds size limit')
    if hashlib.sha256(raw).hexdigest() != expected_sha256:
        raise ValueError(f'Private snapshot file {name} digest mismatch')
    return json.loads(raw, object_pairs_hook=unique_fields)


def _github_paginated(url, token):
    items, page = [], 1
    while True:
        sep = '&' if '?' in url else '?'
        batch = request(f'{url}{sep}per_page=100&page={page}', token)
        if not isinstance(batch, list):
            raise ValueError('Unexpected GitHub inventory response')
        items.extend(batch)
        if len(batch) < 100:
            return items, True
        page += 1
        if page > 20:
            return items, False


def load_github_bundle(manifest, args):
    for label, value in (('schema_approval_comment', args.schema_approval_comment),
                         ('release_approval_comment', args.release_approval_comment)):
        if type(value) is not int or value < 1:
            raise ValueError(f'Require a positive integer {label}')
    base = 'https://api.github.com/repos/' + REPO
    gh_token = os.environ['GH_TOKEN']
    pull = request(f'{base}/pulls/{manifest["reviewed_pr"]}', gh_token)
    reviews, reviews_ok = _github_paginated(f'{base}/pulls/{manifest["reviewed_pr"]}/reviews', gh_token)
    comments, comments_ok = _github_paginated(f'{base}/issues/43/comments', gh_token)
    schema_approval = request(f'{base}/issues/comments/{args.schema_approval_comment}', gh_token)
    release_approval = request(f'{base}/issues/comments/{args.release_approval_comment}', gh_token)
    return {
        'gh_token': gh_token, 'pull': pull, 'reviews': reviews,
        'issue_comments': comments, 'inventories_complete': reviews_ok and comments_ok,
        'schema_approval': schema_approval, 'release_approval': release_approval,
    }


def load_release_approval_bundle(release_approval_comment_id):
    if type(release_approval_comment_id) is not int or release_approval_comment_id < 1:
        raise ValueError('Require a positive integer release_approval_comment')
    base = 'https://api.github.com/repos/' + REPO
    gh_token = os.environ['GH_TOKEN']
    comments, comments_ok = _github_paginated(f'{base}/issues/43/comments', gh_token)
    release_approval = request(f'{base}/issues/comments/{release_approval_comment_id}', gh_token)
    return {
        'gh_token': gh_token,
        'issue_comments': comments,
        'inventories_complete': comments_ok,
        'release_approval': release_approval,
    }


def load_neon_provider(manifest):
    neon_token = os.environ['NEON_API_KEY']
    neon_base = 'https://console.neon.tech/api/v2'
    proj = request(f'{neon_base}/projects/{manifest["project"]}', neon_token)['project']
    branch = request(f'{neon_base}/projects/{manifest["project"]}/branches/{manifest["branch"]}', neon_token)['branch']
    db_info = request(
        f'{neon_base}/projects/{manifest["project"]}/branches/{manifest["branch"]}/databases/{manifest["database"]}',
        neon_token,
    )['database']
    endpoints = request(f'{neon_base}/projects/{manifest["project"]}/endpoints', neon_token)['endpoints']
    return {'project': proj, 'branch': branch, 'database': db_info, 'endpoints': endpoints}


def resolve_neon_branch_endpoint(project_id, branch_id, neon_token):
    endpoints = request(
        f'https://console.neon.tech/api/v2/projects/{project_id}/endpoints', neon_token,
    )['endpoints']
    matching = [
        item for item in endpoints
        if isinstance(item, dict) and item.get('type') == 'read_write'
        and item.get('project_id') == project_id and item.get('branch_id') == branch_id
    ]
    if (len(matching) != 1
            or not isinstance(matching[0].get('host'), str)
            or not re.fullmatch(r'ep-[a-z0-9-]+(?:\.[a-z0-9-]+)+\.neon\.tech', matching[0]['host'])
            or matching[0]['host'].split('.')[0].endswith('-pooler')):
        raise ValueError('Expected one direct non-pooler endpoint on the Neon branch')
    return matching[0]['host']


def load_render_deploys(render, service_id, *, max_pages=25):
    """Cursor-paginate Render deploys so services with >= 20 deploys still validate cleanly."""
    deploys, cursor, seen = [], None, set()
    for _ in range(max_pages):
        query = '?limit=20' + (f'&cursor={urllib.parse.quote(cursor)}' if cursor else '')
        rows = render.api(f'/services/{service_id}/deploys{query}')
        if not isinstance(rows, list):
            raise ValueError('Unexpected Render deploy inventory')
        for row in rows:
            deploy = row['deploy'] if isinstance(row, dict) and 'deploy' in row else row
            if not isinstance(deploy, dict) or not isinstance(deploy.get('id'), str):
                raise ValueError('Malformed Render deploy entry')
            if deploy['id'] not in seen:
                seen.add(deploy['id'])
                deploys.append(deploy)
        if len(rows) < 20:
            return deploys, True
        next_cursor = rows[-1].get('cursor') if isinstance(rows[-1], dict) else None
        if not isinstance(next_cursor, str) or not next_cursor or next_cursor == cursor:
            return deploys, False
        cursor = next_cursor
    return deploys, False


def repo_migrations(root):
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


def check_clean_checkout(root, source_sha):
    def git(*args):
        res = subprocess.run(['git', '-C', str(root), *args], capture_output=True, text=True, check=True)
        return res.stdout.strip()
    if git('rev-parse', 'HEAD') != source_sha or git('status', '--porcelain', '--untracked-files=all'):
        raise ValueError('Run populated release from a clean checkout of source_sha')


def owner_sql_runner(owner_env, *, session_app_name):
    binaries = backup._postgres_tools()
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'} | owner_env | {
        'PGCONNECT_TIMEOUT': owner_env.get('PGCONNECT_TIMEOUT', '20'),
        'PGAPPNAME': session_app_name,
    }

    def exec_sql(query):
        out = subprocess.run(
            [binaries['psql'], '-XqAt', '-v', 'ON_ERROR_STOP=1'],
            input=query.encode('utf-8'), env=env, capture_output=True, timeout=120, check=True,
        ).stdout
        return out.decode('utf-8').strip()

    return exec_sql


def terminate_migration_backend(exec_sql, migration_app_name):
    """Terminate ONLY the PostgreSQL backend opened by a specific migration container."""
    if not isinstance(migration_app_name, str) or not MIGRATION_APP_NAME_RE.fullmatch(migration_app_name):
        raise ValueError('Invalid migration application_name nonce')
    exec_sql(f"""
        SELECT pg_terminate_backend(pid, 5000)
        FROM pg_stat_activity
        WHERE datname = 'goldtech_synthetic'
          AND pid <> pg_backend_pid()
          AND usename = 'goldtech_synthetic_owner'
          AND application_name = '{migration_app_name}';
    """)


def _inspect_migration_history_after_timeout(exec_sql, expected_after, expected_before=None):
    if exec_sql is None:
        return 'uninspected'
    try:
        raw = exec_sql(
            'SELECT coalesce(json_agg("MigrationId" ORDER BY "MigrationId"), \'[]\'::json)::text '
            'FROM public."__EFMigrationsHistory";'
        )
        applied = json.loads(raw)
        if not isinstance(applied, list):
            return 'unverifiable'
        if expected_after is not None:
            if applied == expected_after:
                return 'committed_all_expected'
            if expected_before is not None and applied == expected_before:
                return 'not_committed'
            baseline = set(expected_before or ())
            new_expected = [m for m in expected_after if m not in baseline]
            if any(m in applied for m in new_expected):
                return 'partially_committed'
            return 'not_committed'
        return f'history_count={len(applied)}'
    except Exception:
        return 'unverifiable'


def _remove_migration_container(container_id, container_name, nonce, env):
    target = container_id
    if target is None:
        try:
            found = subprocess.run(
                ['docker', 'ps', '-aq', '--no-trunc', '--filter', f'label=goldtech.migration-run={nonce}'],
                check=True, capture_output=True, env=env, timeout=30,
            ).stdout.decode('ascii').splitlines()
            if len(found) == 1 and re.fullmatch(r'[0-9a-f]{64}', found[0]):
                target = found[0]
        except (subprocess.SubprocessError, OSError):
            pass
    target = target or container_name
    try:
        subprocess.run(
            ['docker', 'rm', '-fv', target],
            check=True, capture_output=True, env=env, timeout=60,
        )
        return True
    except (subprocess.SubprocessError, OSError):
        return False


def apply_ef_migration(image, owner_env, *, exec_sql=None, operation='populated-migrate',
                       expected_after=None, expected_before=None, timeout=300):
    if not isinstance(operation, str) or not _OPERATION_RE.fullmatch(operation):
        raise ValueError('Invalid migration operation label')
    nonce = secrets.token_hex(16)
    container_name = f'goldtech-mig-{nonce}'
    mig_app_name = container_name
    escaped = {k: '"' + v.replace('"', '""') + '"' for k, v in owner_env.items()}
    conn = (
        f'Host={escaped["PGHOST"]};Port={escaped["PGPORT"]};Database={escaped["PGDATABASE"]};'
        f'Username={escaped["PGUSER"]};Password={escaped["PGPASSWORD"]};'
        f'Application Name={mig_app_name};'
        'SSL Mode=VerifyFull;Channel Binding=Require;GSS Encryption Mode=Disable;Include Error Detail=false'
    )
    env = {'PATH': '/usr/local/bin:/usr/bin:/bin', 'ConnectionStrings__Database': conn,
           'StagingRuntimeRole': 'true'}
    for key in ('DOCKER_HOST', 'HOME'):
        if key in os.environ:
            env[key] = os.environ[key]
    container_id = None
    timed_out = False
    interrupted = False
    failed = False
    container_cleaned = False
    try:
        created = subprocess.run(
            ['docker', 'create', '--name', container_name,
             '--label', f'goldtech.operation={operation}',
             '--label', f'goldtech.migration-run={nonce}',
             '--entrypoint', 'dotnet',
             '-e', 'ConnectionStrings__Database', '-e', 'StagingRuntimeRole',
             image, 'Goldtech.Api.dll', '--migrate'],
            check=True, capture_output=True, env=env, timeout=60,
        ).stdout.decode('ascii').strip()
        if not re.fullmatch(r'[0-9a-f]{64}', created):
            raise ValueError('Migration container returned an invalid ID')
        container_id = created
        subprocess.run(
            ['docker', 'start', '-a', container_id],
            check=True, capture_output=True, env=env, timeout=timeout,
        )
    except subprocess.TimeoutExpired:
        timed_out = True
    except KeyboardInterrupt:
        interrupted = True
        raise
    except (subprocess.SubprocessError, OSError):
        failed = True
    finally:
        container_cleaned = _remove_migration_container(container_id, container_name, nonce, env)
        if (timed_out or interrupted or failed) and exec_sql is not None:
            try:
                terminate_migration_backend(exec_sql, mig_app_name)
            except Exception:
                pass
    if timed_out:
        history_state = _inspect_migration_history_after_timeout(exec_sql, expected_after, expected_before)
        raise ValueError(
            f'Incremental EF migration timed out after {timeout}s '
            f'(container_cleaned={container_cleaned}, migration_history_state={history_state})'
        ) from None
    if failed:
        raise ValueError('Incremental EF migration execution failed') from None


def _check_ready_status(smoke, expected_status):
    try:
        smoke.wait_ready(expected_status=expected_status)
    except TypeError:
        smoke.wait_ready()
        _, body = smoke.call('/health/ready', {200})
        if not isinstance(body, dict) or body.get('status') != expected_status:
            raise ValueError(
                f'Render /health/ready returned unexpected status (expected {expected_status})'
            ) from None


def _verify_maintenance_login_503(smoke):
    p_headers, problem = smoke.call('/api/v1/auth/login', {503}, payload={'username': '', 'password': ''})
    if (p_headers.get('Content-Type', '').split(';', 1)[0] != 'application/problem+json'
            or not isinstance(problem, dict) or problem.get('status') != 503
            or problem.get('code') != 'maintenance_barrier'):
        raise ValueError('Live server-side maintenance barrier is not active on /api/v1/auth/login')


def verify_closed_edge(origin, *, smoke_factory=Smoke):
    """Verify candidate image in closed bootstrap mode (200 maintenance_bootstrap, login 503)."""
    smoke = smoke_factory(origin)
    _check_ready_status(smoke, 'maintenance_bootstrap')
    _verify_maintenance_login_503(smoke)


def verify_canary_edge(origin, *, smoke_factory=Smoke, require_strict_csp=False):
    """Verify HTTPS edge headers, readiness (200 ready), and live 503 maintenance_barrier on login."""
    smoke = smoke_factory(origin)
    _check_ready_status(smoke, 'ready')
    headers, _ = smoke.call('/', {200})
    validate_ingress_headers(headers, require_strict_csp=require_strict_csp, suffix=' during canary')
    smoke.call('/openapi/v1.json', {404})
    redirect, _ = smoke.call('/', {301, 302, 307, 308}, origin=origin.replace('https:', 'http:', 1))
    if redirect.get('Location', '').rstrip('/') != origin:
        raise ValueError('Render HTTP edge did not redirect to HTTPS origin during canary')
    smoke.call('/', {400, 403, 404, 421}, headers={'Host': 'rejected.invalid'})
    _verify_maintenance_login_503(smoke)


def verify_open_edge(origin, *, smoke_factory=Smoke):
    """Verify post-release edge readiness and open login (HTTP 400, not 503 maintenance_barrier)."""
    smoke = smoke_factory(origin)
    smoke.edge()


def run_canary_acceptance(origin, contract, *, smoke_factory=Smoke, canary_probe=None):
    verify_canary_edge(origin, smoke_factory=smoke_factory)
    if canary_probe is not None:
        canary_probe(origin, contract)
