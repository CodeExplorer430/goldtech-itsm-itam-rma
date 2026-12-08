"""Guarded deployments to existing synthetic staging resources; standard library only."""
import argparse
import base64
import hashlib
import io
import json
import os
from pathlib import Path
import re
import stat
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

REPO = 'CodeExplorer430/goldtech-itsm-itam-rma'
GITHUB_ACTIONS_APP_ID = 15368
REQUIRED_PUSH_JOBS = {
    'bootstrap.yml': ('repository',),
    'dotnet.yml': ('api', 'Backend compilation and PostgreSQL integration (merge)'),
    'clients.yml': (
        'windows',
        'Windows desktop unit tests',
        'Windows WPF compilation (no UI test)',
        'Linux desktop API PostgreSQL integration',
        'React TypeScript build and Vitest unit tests',
        'Flutter analyzer and widget tests (no device test)',
        'Automated Windows smoke (not interactive acceptance)',
    ),
    'backend-evidence.yml': ('AI qualification harness and generated contract fixtures',),
    'staging-validation.yml': ('configuration',),
}


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def request(url, token=None, data=None, content_type='application/json', method=None):
    headers = {'Accept': 'application/json', 'User-Agent': 'Goldtech-staging'}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    if data is not None:
        headers['Content-Type'] = content_type
        if not isinstance(data, bytes):
            data = json.dumps(data).encode()
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    with urllib.request.build_opener(NoRedirect()).open(req, timeout=30) as response:
        body = response.read(4 * 1024 * 1024)
        return json.loads(body) if 'json' in response.headers.get('Content-Type', '') else body


def validate_revision(sha, head):
    if not re.fullmatch('[0-9a-f]{40}', sha) or sha != head:
        raise ValueError('Source must be the exact current main SHA')


def validate_run(run, sha, workflow):
    if any(run.get(key) != value for key, value in {
        'head_sha': sha, 'head_branch': 'main', 'event': 'push',
        'path': '.github/workflows/' + workflow,
        'status': 'completed', 'conclusion': 'success',
    }.items()):
        raise ValueError(f'Required main push workflow did not pass: {workflow}')


def validate_checks(checks, sha, required):
    for name in required:
        matching = [
            check for check in checks
            if check['name'] == name and check.get('head_sha') == sha
            and (check.get('app') or {}).get('id') == GITHUB_ACTIONS_APP_ID
        ]
        latest = max(matching, key=lambda check: check['id'], default={})
        if latest.get('status') != 'completed' or latest.get('conclusion') != 'success':
            raise ValueError(f'Required main push check did not pass: {name}')


def validate_origin(origin):
    parsed = urllib.parse.urlsplit(origin)
    if parsed.scheme != 'https' or not parsed.hostname or parsed.username or parsed.password or parsed.path not in ('', '/') or parsed.query or parsed.fragment:
        raise ValueError('Expected a bare HTTPS origin')
    return origin.rstrip('/')


def validate_target_binding(provider):
    # Same-source success alone cannot prove which service/database was migrated.
    if provider == 'render':
        raise ValueError('Render is disabled pending a reviewed target-bound migration evidence contract')


def package(root, output):
    if not (root / 'index.html').is_file():
        raise ValueError('Independent landing build must contain index.html')
    files = sorted(root.rglob('*'))
    for path in files:
        if path.is_symlink() or path.name.startswith('.env') or path.suffix.lower() in ('.pem', '.key', '.pfx'):
            raise ValueError('Landing artifact contains a symlink or secret file')
    with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
        for path in files:
            if path.is_file():
                archive.write(path, path.relative_to(root))


def validate_migration(run, sha):
    if any(run.get(key) != value for key, value in {
        'head_sha': sha, 'head_branch': 'main', 'event': 'workflow_dispatch', 'status': 'completed',
        'conclusion': 'success', 'path': '.github/workflows/staging-migrate.yml'
    }.items()):
        raise ValueError('Missing successful same-source staging migration preflight')


def validate_render_migration_evidence(proof, target, run_id):
    """Compare protected preflight evidence with independently selected release inputs."""
    patterns = {
        'source_sha': r'[0-9a-f]{40}',
        'image_digest': r'sha256:[0-9a-f]{64}',
        'service_id': r'srv-[a-z0-9]+',
        'project_id': r'[a-z0-9]+(?:-[a-z0-9]+)+',
        'branch_id': r'br-[a-z0-9]+(?:-[a-z0-9]+)*',
        'database': r'goldtech_synthetic',
    }
    if not isinstance(proof, dict) or not isinstance(target, dict):
        raise ValueError('Expected structured migration evidence and release target')
    for field, pattern in patterns.items():
        value = target.get(field)
        if not isinstance(value, str) or not re.fullmatch(pattern, value) or proof.get(field) != value:
            raise ValueError(f'Migration evidence target mismatch: {field}')
    if type(run_id) is not int or run_id < 1 or type(proof.get('run_id')) is not int or proof['run_id'] != run_id:
        raise ValueError('Migration evidence must match its workflow run ID')
    if type(proof.get('postgres_major')) is not int or proof['postgres_major'] != 18:
        raise ValueError('Migration evidence must identify PostgreSQL 18')
    backup = proof.get('backup_sha256')
    if not isinstance(backup, str) or not re.fullmatch(r'[0-9a-f]{64}', backup):
        raise ValueError('Migration evidence must include the verified backup digest')
    for field in ('restore_verified', 'runtime_grants_verified', 'migrations_verified'):
        if proof.get(field) is not True:
            raise ValueError(f'Required migration verification missing: {field}')


def validate_environment(environment):
    rules = environment.get('protection_rules') or []
    if environment.get('name') != 'staging' or not any(
        rule.get('type') == 'required_reviewers' and
        rule.get('prevent_self_review') is True and
        isinstance(rule.get('reviewers'), list) and bool(rule['reviewers'])
        for rule in rules
    ):
        raise ValueError('Staging must require human reviewers and prevent self-review')


def verify_main(sha, token):
    base = 'https://api.github.com/repos/' + REPO
    main_ref = base + '/git/ref/heads/main'
    validate_revision(sha, request(main_ref, token)['object']['sha'])
    for workflow, required in REQUIRED_PUSH_JOBS.items():
        query = f'branch=main&event=push&head_sha={sha}&per_page=1'
        runs = request(f'{base}/actions/workflows/{workflow}/runs?{query}', token)['workflow_runs']
        if not runs:
            raise ValueError(f'Required workflow has no current main push run: {workflow}')
        run = runs[0]
        validate_run(run, sha, workflow)
        # Scope checks to this run to exclude other events on the same commit.
        suite_id = run['check_suite_id']
        checks = []
        page = 1
        while True:
            url = f'{base}/check-suites/{suite_id}/check-runs?filter=all&per_page=100&page={page}'
            batch = request(url, token)['check_runs']
            checks.extend(batch)
            if len(batch) < 100:
                break
            page += 1
        validate_checks(checks, sha, required)
    validate_revision(sha, request(main_ref, token)['object']['sha'])


def gate(sha, migration_run):
    token = os.environ['GH_TOKEN']
    base = 'https://api.github.com/repos/' + REPO
    validate_environment(request(base + '/environments/staging', token))
    verify_main(sha, token)
    if migration_run:
        if not migration_run.isdigit():
            raise ValueError('Migration evidence must be a workflow run ID')
        run = request(base + '/actions/runs/' + migration_run, token)
        validate_migration(run, sha)


def vercel_files(artifact):
    with zipfile.ZipFile(io.BytesIO(artifact)) as archive:
        members = archive.infolist()
        # shortcut: inline only the small landing build; use Vercel's digest uploads if it grows.
        if sum(member.file_size for member in members) > 2 * 1024 * 1024:
            raise ValueError('Landing assets exceed the inline deployment budget')
        files = {}
        static_path = r'(?:index[.]html|(?:assets|brand)/[a-zA-Z0-9_-]+[.](?:js|css|png|svg|webp|woff2)|manifests/releases[.]json)'
        for member in members:
            name = member.filename
            if not re.fullmatch(static_path, name) or name in files or stat.S_ISLNK(member.external_attr >> 16):
                raise ValueError('Landing artifact contains unexpected or duplicate content')
            files[name] = archive.read(member)
    if 'index.html' not in files:
        raise ValueError('Landing artifact is missing index.html')
    files['vercel.json'] = Path(__file__).with_name('vercel.json').read_bytes()
    return [dict(file=name, data=base64.b64encode(data).decode('ascii'), encoding='base64')
            for name, data in sorted(files.items())]


def validate_vercel_deployment(deployment, deployment_id, project_id, sha, digest):
    metadata = deployment.get('meta') or {}
    if (deployment.get('id') != deployment_id or deployment.get('projectId') != project_id
            or deployment.get('target') is not None or deployment.get('readyState') != 'READY'
            or metadata.get('sourceSha') != sha or metadata.get('artifactSha256') != digest):
        raise ValueError('Vercel preview identity or provenance does not match')
    host = deployment.get('url', '')
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,62}[.]vercel[.]app', host):
        raise ValueError('Expected the generated HTTPS preview hostname')
    return 'https://' + host


def require_preview_protection(origin):
    try:
        request(origin + '/')
    except urllib.error.HTTPError as error:
        if error.code not in (401, 403):
            raise ValueError('Preview protection could not be verified') from None
    else:
        raise ValueError('Vercel preview content is publicly accessible')


def deploy(args):
    validate_target_binding(args.provider)
    artifact = Path(args.artifact)
    artifact_bytes = artifact.read_bytes()
    digest = hashlib.sha256(artifact_bytes).hexdigest()
    if digest != Path(args.artifact + '.sha256').read_text().strip():
        raise ValueError('Artifact checksum mismatch')
    files = vercel_files(artifact_bytes)
    gate(args.sha, None)
    team_id = os.environ['VERCEL_TEAM_ID']
    project_id = os.environ['VERCEL_PROJECT_ID']
    token = os.environ['VERCEL_TOKEN']
    if not re.fullmatch(r'team_[a-zA-Z0-9]+', team_id) or not re.fullmatch(r'prj_[a-zA-Z0-9]+', project_id) or not token:
        raise ValueError('An existing Vercel project and workspace are required')
    base = 'https://api.vercel.com'
    query = '?teamId=' + team_id
    project = request(f'{base}/v9/projects/{project_id}{query}', token)
    protection = (project.get('ssoProtection') or {}).get('deploymentType')
    if (project.get('id') != project_id or project.get('accountId') != team_id
            or protection not in {'all', 'all_except_custom_domains', 'preview', 'prod_deployment_urls_and_all_previews'}
            or any(project.get(field) for field in (
                'link', 'rootDirectory', 'buildCommand', 'installCommand', 'outputDirectory',
                'framework', 'env', 'commandForIgnoringBuildStep', 'protectionBypass',
                'deploymentProtectionExceptions'))):
        raise ValueError('Vercel requires a protected unlinked static project with default build settings')

    proof = Path('deployment-provenance.json')
    provenance = dict(source_sha=args.sha, artifact_sha256=digest, provider='vercel',
                      configuration_sha256=hashlib.sha256(Path(__file__).with_name('vercel.json').read_bytes()).hexdigest(),
                      run_id=os.environ['GITHUB_RUN_ID'], project_id=project_id, state='started')
    proof.write_text(json.dumps(provenance, indent=2))
    result = request(f'{base}/v13/deployments{query}', token, data={
        'project': project_id, 'name': project['name'], 'files': files,
        'meta': dict(sourceSha=args.sha, artifactSha256=digest),
    })
    deployment_id = result.get('id', '')
    if not re.fullmatch(r'dpl_[a-zA-Z0-9]+', deployment_id):
        raise ValueError('Unexpected Vercel deployment identifier')
    provenance['deployment_id'] = deployment_id
    proof.write_text(json.dumps(provenance, indent=2))
    for _ in range(24):
        deployment = request(f'{base}/v13/deployments/{deployment_id}{query}', token)
        state = deployment.get('readyState')
        if state == 'READY':
            origin = validate_vercel_deployment(deployment, deployment_id, project_id, args.sha, digest)
            break
        if state in {'ERROR', 'CANCELED'}:
            raise ValueError('Vercel deployment failed')
        time.sleep(5)
    else:
        raise ValueError('Vercel preview readiness timed out')
    require_preview_protection(origin)
    provenance.update(state='preview_protection_verified', origin=origin)
    proof.write_text(json.dumps(provenance, indent=2))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('command', choices=['gate', 'package', 'deploy', 'check-render-evidence'])
    parser.add_argument('--sha', required=True)
    parser.add_argument('--provider', choices=['vercel', 'render'], required=True)
    parser.add_argument('--artifact', default='landing.zip')
    parser.add_argument('--directory', default='apps/landing/dist')
    parser.add_argument('--migration-run', default='')
    parser.add_argument('--migration-evidence', type=Path)
    parser.add_argument('--render-target', type=Path)
    args = parser.parse_args()
    try:
        if args.command == 'check-render-evidence':
            if (args.provider != 'render' or not args.migration_run.isascii()
                    or not args.migration_run.isdecimal()
                    or args.migration_evidence is None or args.render_target is None):
                raise ValueError('Render target, proof file and workflow run ID required')
            target = json.loads(args.render_target.read_text())
            if not isinstance(target, dict) or target.get('source_sha') != args.sha:
                raise ValueError('Render target must match the requested source SHA')
            validate_render_migration_evidence(
                json.loads(args.migration_evidence.read_text()), target, int(args.migration_run))
        elif args.command == 'gate':
            validate_target_binding(args.provider)
            gate(args.sha, args.migration_run if args.provider == 'render' else None)
        elif args.command == 'package':
            package(Path(args.directory), Path(args.artifact))
            Path(args.artifact + '.sha256').write_text(hashlib.sha256(Path(args.artifact).read_bytes()).hexdigest())
        else:
            deploy(args)
    except (ValueError, KeyError, OSError, zipfile.BadZipFile) as error:
        # Provider bodies and environment contents can contain credentials or source records.
        print('Staging action failed (' + type(error).__name__ + '); review protected configuration and provider status.', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
