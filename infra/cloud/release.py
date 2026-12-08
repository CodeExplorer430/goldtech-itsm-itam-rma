"""Guarded deployments to existing synthetic staging resources; standard library only."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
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


def validate_published_site(site, deployment_id, origin):
    if validate_origin(site['ssl_url']) != origin or (site.get('published_deploy') or {}).get('id') != deployment_id:
        raise ValueError('Netlify has not published this deployment at the expected HTTPS origin')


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


def validate_render(service):
    if service.get('type') != 'web_service' or service.get('autoDeploy') != 'no' or service.get('repo', '').removesuffix('.git') != 'https://github.com/' + REPO or service.get('serviceDetails', {}).get('env') != 'docker':
        raise ValueError('Render requires an existing manual Docker service for this repository')


def validate_migration(run, sha):
    if any(run.get(key) != value for key, value in {
        'head_sha': sha, 'event': 'workflow_dispatch', 'status': 'completed',
        'conclusion': 'success', 'path': '.github/workflows/staging-migrate.yml'
    }.items()):
        raise ValueError('Missing successful same-source staging migration preflight')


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


def poll(url, token, ready, failed):
    for _ in range(60):
        result = request(url, token)
        state = result.get('status', result.get('state'))
        if state == ready:
            return result
        if state in failed:
            raise ValueError('Provider deployment failed')
        time.sleep(5)
    raise ValueError('Provider readiness timed out after bounded polling')


def deploy(args):
    validate_target_binding(args.provider)
    origin = validate_origin(os.environ['STAGING_ORIGIN'])
    artifact = Path(args.artifact)
    digest = hashlib.sha256(artifact.read_bytes()).hexdigest()
    if digest != Path(args.artifact + '.sha256').read_text().strip():
        raise ValueError('Artifact checksum mismatch')
    gate(args.sha, args.migration_run if args.provider == 'render' else None)
    provenance = dict(source_sha=args.sha, artifact_sha256=digest, provider=args.provider,
                      run_id=os.environ['GITHUB_RUN_ID'], state='started')
    Path('deployment-provenance.json').write_text(json.dumps(provenance, indent=2))
    if args.provider == 'netlify':
        token = os.environ['NETLIFY_AUTH_TOKEN']
        site_id = os.environ['NETLIFY_SITE_ID']
        if not re.fullmatch('[0-9a-f-]{36}', site_id):
            raise ValueError('Expected an existing Netlify site UUID')
        base = 'https://api.netlify.com/api/v1'
        site = request(base + '/sites/' + site_id, token)
        if validate_origin(site['ssl_url']) != origin:
            raise ValueError('Netlify site origin mismatch')
        provenance['previous_deployment'] = (site.get('published_deploy') or {}).get('id')
        result = request(base + '/sites/' + site_id + '/deploys?title=' + args.sha,
                         token, artifact.read_bytes(), 'application/zip')
        provenance['deployment_id'] = result['id']
        Path('deployment-provenance.json').write_text(json.dumps(provenance, indent=2))
        poll(base + '/deploys/' + result['id'], token, 'ready', {'error', 'rejected'})
        validate_published_site(request(base + '/sites/' + site_id, token), result['id'], origin)
        request(origin + '/')
    else:
        if not args.migration_run:
            raise ValueError('Render requires reviewed migration preflight run ID')
        if os.environ.get('SYNTHETIC_PREVIEW_APPROVED') != 'true':
            raise ValueError('Protected environment must approve synthetic disposable preview')
        token = os.environ['RENDER_API_KEY']
        service_id = os.environ['RENDER_SERVICE_ID']
        if not re.fullmatch('srv-[a-z0-9]+', service_id):
            raise ValueError('Expected an existing Render service ID')
        base = 'https://api.render.com/v1/services/' + service_id
        service = request(base, token)
        validate_render(service)
        if validate_origin(service['serviceDetails']['url']) != origin:
            raise ValueError('Render service origin mismatch')
        # Check explicit service overrides; never emit returned secret values.
        rows = request(base + '/env-vars?limit=100', token)
        env = {r['envVar']['key']: r['envVar']['value'] for r in rows}
        if any(env.get(key, '').lower() != 'false' for key in ('Ai__Enabled', 'Ai__AllowExternalSynthetic', 'Ai__SyntheticDataOnly')):
            raise ValueError('Render must explicitly disable AI and external synthetic provider flags')
        previous = request(base + '/deploys?limit=100', token)
        provenance['previous_deployment'] = next((row['deploy']['id'] for row in previous if row['deploy'].get('status') == 'live'), None)
        result = request(base + '/deploys', token, {'commitId': args.sha, 'clearCache': 'do_not_clear'})
        provenance['deployment_id'] = result['id']
        Path('deployment-provenance.json').write_text(json.dumps(provenance, indent=2))
        deployed = poll(base + '/deploys/' + result['id'], token, 'live', {'build_failed', 'update_failed', 'canceled', 'deactivated'})
        if deployed.get('commit', {}).get('id') != args.sha:
            raise ValueError('Render deployed revision mismatch')
        for route in ('/health/live', '/health/ready'):
            request(origin + route)
        try:
            request(origin + '/api/v1/tickets')
        except urllib.error.HTTPError as error:
            if error.code != 401:
                raise ValueError('Unauthorized smoke did not return 401') from None
        else:
            raise ValueError('Unauthorized API request unexpectedly succeeded')
    provenance['state'] = 'https_smoke_passed'
    Path('deployment-provenance.json').write_text(json.dumps(provenance, indent=2))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('command', choices=['gate', 'package', 'deploy'])
    parser.add_argument('--sha', required=True)
    parser.add_argument('--provider', choices=['netlify', 'render'], required=True)
    parser.add_argument('--artifact', default='landing.zip')
    parser.add_argument('--directory', default='apps/landing/dist')
    parser.add_argument('--migration-run', default='')
    args = parser.parse_args()
    try:
        if args.command == 'gate':
            validate_target_binding(args.provider)
            gate(args.sha, args.migration_run if args.provider == 'render' else None)
        elif args.command == 'package':
            package(Path(args.directory), Path(args.artifact))
            Path(args.artifact + '.sha256').write_text(hashlib.sha256(Path(args.artifact).read_bytes()).hexdigest())
        else:
            deploy(args)
    except (ValueError, KeyError, OSError) as error:
        # Provider bodies and environment contents can contain credentials or source records.
        print('Staging action failed (' + type(error).__name__ + '); review protected configuration and provider status.', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
