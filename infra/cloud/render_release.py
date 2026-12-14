"""Deploy exactly one staging service using the authenticated Render API."""
import hashlib
import http.cookiejar
import json
import os
import re
import secrets
import time
import urllib.error
import urllib.parse
import urllib.request

from infra.cloud.release import NoRedirect, request, tls_context, validate_origin

NAME = 'goldtech-synthetic-preview'
POPULATED_NAME = 'goldtech-service-portal'
SERVICE_ID = r'srv-[a-z0-9]+'
DEPLOY_ID = r'dep-[a-z0-9]+'
ACTIVE = {'created', 'queued', 'build_in_progress', 'pre_deploy_in_progress', 'update_in_progress'}
STRICT_CSP = (
    "default-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; "
    "img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; "
    "font-src 'self'; form-action 'self'"
)
REQUIRED_PERMISSIONS_TOKENS = ('camera=()', 'microphone=()', 'geolocation=()')


def _parse_csp(header_value):
    if not isinstance(header_value, str) or not header_value.strip():
        return None
    directives = {}
    for raw in header_value.split(';'):
        part = raw.strip()
        if not part:
            continue
        pieces = part.split(None, 1)
        if len(pieces) != 2:
            return None
        name = pieces[0].casefold()
        value = ' '.join(pieces[1].split())
        if name in directives or not value:
            return None
        directives[name] = value
    return directives or None


STRICT_CSP_DIRECTIVES = _parse_csp(STRICT_CSP)
LEGACY_MINIMAL_CSP_DIRECTIVES = {'frame-ancestors': "'none'"}


def validate_ingress_headers(headers, *, require_strict_csp=False, suffix=''):
    """Validate Render HTTPS security headers, supporting strict F-19 CSP + Permissions-Policy."""
    if not headers.get('Strict-Transport-Security'):
        raise ValueError(f'Render HTTPS response lacks HSTS{suffix}')
    expected = {
        'X-Content-Type-Options': 'nosniff',
        'Referrer-Policy': 'no-referrer',
        'Cache-Control': 'no-store',
    }
    if any(headers.get(name) != value for name, value in expected.items()):
        raise ValueError(f'Render security headers differ from the reviewed ingress policy{suffix}')
    parsed_csp = _parse_csp(headers.get('Content-Security-Policy'))
    csp_ok = parsed_csp == STRICT_CSP_DIRECTIVES or (
        not require_strict_csp and parsed_csp == LEGACY_MINIMAL_CSP_DIRECTIVES
    )
    if not csp_ok or parsed_csp.get('frame-ancestors') != "'none'":
        raise ValueError(f'Render security headers differ from the reviewed ingress policy{suffix}')
    permissions = headers.get('Permissions-Policy')
    if require_strict_csp or permissions is not None:
        if not isinstance(permissions, str):
            raise ValueError(f'Render security headers differ from the reviewed ingress policy{suffix}')
        tokens = {item.strip().casefold() for item in permissions.split(',') if item.strip()}
        if not all(token in tokens for token in REQUIRED_PERMISSIONS_TOKENS):
            raise ValueError(f'Render security headers differ from the reviewed ingress policy{suffix}')


def settings_digest(settings):
    if not isinstance(settings, dict) or any(
        not isinstance(k, str) or not isinstance(v, str) for k, v in settings.items()
    ):
        raise ValueError('Invalid Render environment settings')
    raw = json.dumps(settings, sort_keys=True, separators=(',', ':')).encode('utf-8')
    return hashlib.sha256(raw).hexdigest()


def _barrier_commitment(settings):
    mode = settings.get('MaintenanceBarrier__Mode')
    expires = settings.get('MaintenanceBarrier__ExpiresAt')
    return mode, (expires if mode == 'canary' else None)


def validate_service(service, workspace, service_id=None, *, expected_name=NAME):
    details = service['serviceDetails']
    if (service['name'] != expected_name or service['ownerId'] != workspace or service['type'] != 'web_service'
            or service['autoDeploy'] != 'no' or not re.fullmatch(SERVICE_ID, service['id'])
            or (service_id is not None and service['id'] != service_id)
            or any(details.get(key) != val for key, val in {
                'plan': 'free', 'region': 'singapore', 'runtime': 'image', 'numInstances': 1,
                'healthCheckPath': '/health/ready',
            }.items()) or details.get('disk') or details.get('preDeployCommand')
            or details.get('envSpecificDetails', {}).get('dockerCommand')):
        raise ValueError('Render service does not match the approved free staging configuration')
    origin = validate_origin(details['url'])
    if not re.fullmatch(r'https://[a-z0-9-]+\.onrender\.com', origin):
        raise ValueError('Expected the native Render HTTPS origin')
    return origin


def validate_deploy(deploy, deploy_id, image):
    if (not re.fullmatch(DEPLOY_ID, deploy_id) or deploy['id'] != deploy_id or deploy['status'] != 'live'
            or deploy.get('image', {}).get('ref') != image
            or deploy['image'].get('sha') != image.split('@')[1]):
        raise ValueError('Render live deployment is not bound to the verified registry digest')


class Render:
    def __init__(self, workspace, *, expected_name=NAME):
        if not re.fullmatch(r'(?:tea|usr|ws)-[a-z0-9]+', workspace):
            raise ValueError('Supply the approved Render workspace ID')
        self.workspace = workspace
        self.expected_name = expected_name
        self.token = os.environ['RENDER_API_KEY']

    def api(self, path, data=None, method=None):
        return request('https://api.render.com/v1' + path, self.token, data, method=method)

    def service(self, service_id):
        if not re.fullmatch(SERVICE_ID, service_id):
            raise ValueError('Invalid Render service ID')
        service = self.api(f'/services/{service_id}')
        origin = validate_service(service, self.workspace, service_id, expected_name=self.expected_name)
        if self.api(f'/services/{service_id}/custom-domains?limit=1'):
            raise ValueError('Custom domains are outside the approved Render configuration')
        groups = self.api('/env-groups?' + urllib.parse.urlencode(dict(limit=100, ownerId=self.workspace)))
        if len(groups) >= 100 or any(link['id'] == service_id for row in groups
                                    for link in row['serviceLinks']):
            raise ValueError('Cannot verify the absence of linked environment groups')
        if self.api(f'/services/{service_id}/secret-files?limit=1'):
            raise ValueError('Unexpected Render service secret files')
        return service, origin

    def create_or_find(self, image, registry_credential):
        query = urllib.parse.urlencode(dict(ownerId=self.workspace, name=NAME, limit=100))
        rows = self.api('/services?' + query)
        if len(rows) >= 100:
            raise ValueError('Unexpected Render service inventory')
        matches = [item['service'] for item in rows if item['service']['name'] == NAME]
        if len(matches) > 1:
            raise ValueError('Expected a unique staging service')
        if matches:
            if matches[0].get('imagePath', '').split('@')[0] != image.split('@')[0]:
                raise ValueError('The existing Render service does not use the reviewed registry package')
            return self.service(matches[0]['id'])
        if not re.fullmatch(r'rgc-[a-z0-9]+', registry_credential):
            raise ValueError('Supply the approved private registry credential ID')
        created = self.api('/services', {
            'name': NAME, 'ownerId': self.workspace, 'type': 'web_service', 'autoDeploy': 'no',
            'image': dict(imagePath=image, ownerId=self.workspace, registryCredentialId=registry_credential),
            'serviceDetails': dict(runtime='image', plan='free', region='singapore',
                                   healthCheckPath='/health/ready', numInstances=1),
        })
        return self.service(created['service']['id'])

    def current(self, service):
        return [entry['deploy'] for entry in self.api(f'/services/{service}/deploys?limit=20')]

    def environment(self, service):
        rows = self.api(f'/services/{service}/env-vars?limit=100')
        if len(rows) >= 100:
            raise ValueError('Unexpected Render environment inventory')
        return {item['envVar']['key']: item['envVar']['value'] for item in rows}

    def settings(self, origin, connection):
        return {
            'ASPNETCORE_ENVIRONMENT': 'Staging', 'ConnectionStrings__Database': connection,
            'RenderIngress__Host': urllib.parse.urlsplit(origin).hostname,
            'Ai__Enabled': 'false', 'Ai__AllowExternalSynthetic': 'false', 'Ai__SyntheticDataOnly': 'false',
        }

    def _validate_pending_commitment(self, pending, service, image, phase, settings):
        env_hash = settings_digest(settings)
        barrier_mode, canary_expires_at = _barrier_commitment(settings)
        if pending.get('service_id') != service or pending.get('image') != image:
            raise ValueError('Render operation is bound to another release')
        if 'phase' in pending and pending['phase'] != phase:
            raise ValueError('Render operation phase mismatch')
        if 'barrier_mode' in pending and pending['barrier_mode'] != barrier_mode:
            raise ValueError('Render operation barrier mode mismatch')
        if 'canary_expires_at' in pending and pending['canary_expires_at'] != canary_expires_at:
            raise ValueError('Render operation canary_expires_at mismatch')
        if 'env_sha256' in pending and pending['env_sha256'] != env_hash:
            raise ValueError('Render operation environment drift against persisted commitment')

    def check_deploy_preconditions(self, service, image, settings, ledger, phase):
        """Read-only reconciliation before mutating DB or Render on a potential retry."""
        phase_name = phase + '-operation'
        try:
            pending = ledger.read(phase_name)
        except FileNotFoundError:
            return None
        self._validate_pending_commitment(pending, service, image, phase, settings)
        if self.environment(service) != settings:
            if pending.get('requested') or pending.get('deploy_id'):
                raise ValueError('Render environment drift after a deployment request')
        if 'deploy_id' in pending:
            if not re.fullmatch(DEPLOY_ID, pending['deploy_id']):
                raise ValueError('Invalid recorded Render deployment ID')
        else:
            new = [d for d in self.current(service) if d['id'] not in pending['previous_ids']]
            if len(new) > 1:
                raise ValueError('Concurrent Render deployments require reconciliation')
            if not new and pending.get('requested'):
                raise ValueError('Prior Render deploy request has an unknown outcome')
            if new and not pending.get('requested'):
                raise ValueError('Concurrent Render deployments require reconciliation')
            if new and (new[0].get('image') or {}).get('ref') not in (None, image):
                raise ValueError('Concurrent Render deployments require reconciliation')
        return pending

    def _patch_service_image(self, service, service_state, image):
        image_patch = {'imagePath': image}
        cred_id = (service_state.get('registryCredential') or {}).get('id')
        if cred_id:
            image_patch['registryCredentialId'] = cred_id
        self.api(f'/services/{service}', {'image': image_patch}, method='PATCH')
        refreshed, _ = self.service(service)
        if refreshed.get('imagePath') != image:
            raise ValueError('Render service image update did not match target image')
        return refreshed

    def deploy(self, service, image, settings, ledger, phase):
        path = f'/services/{service}'
        phase_name = phase + '-operation'
        env_hash = settings_digest(settings)
        barrier_mode, canary_expires_at = _barrier_commitment(settings)
        try:
            pending = ledger.read(phase_name)
        except FileNotFoundError:
            before = self.current(service)
            pending = {
                'service_id': service,
                'image': image,
                'phase': phase,
                'env_sha256': env_hash,
                'barrier_mode': barrier_mode,
                'canary_expires_at': canary_expires_at,
                'operation_id': secrets.token_hex(16),
                'previous_ids': [d['id'] for d in before],
            }
            ledger.write(phase_name, pending)
        self._validate_pending_commitment(pending, service, image, phase, settings)
        if self.environment(service) != settings:
            if pending.get('requested') or pending.get('deploy_id'):
                raise ValueError('Render environment drift after a deployment request')
            # An initial image-backed service can attempt startup before configuration. It has no DB secret.
            until = time.monotonic() + 300
            while True:
                deploys_now = self.current(service)
                if any(d['id'] not in pending['previous_ids'] for d in deploys_now):
                    raise ValueError('Concurrent Render deployments require reconciliation')
                if not any(d['status'] in ACTIVE for d in deploys_now):
                    break
                if time.monotonic() >= until:
                    raise ValueError('A previous Render deploy did not settle')
                time.sleep(5)
            self.api(path + '/env-vars', [dict(key=k, value=v) for k, v in settings.items()], method='PUT')
            if self.environment(service) != settings:
                raise ValueError('Render runtime environment does not match')

        def new_deploys():
            new = [d for d in self.current(service) if d['id'] not in pending['previous_ids']]
            if len(new) > 1:
                raise ValueError('Concurrent Render deployments require reconciliation')
            return new

        if 'deploy_id' in pending:
            if not re.fullmatch(DEPLOY_ID, pending['deploy_id']):
                raise ValueError('Invalid recorded Render deployment ID')
        else:
            new = new_deploys()
            if not new and pending.get('requested'):
                raise ValueError('Prior Render deploy request has an unknown outcome')
            if new and not pending.get('requested'):
                raise ValueError('Concurrent Render deployments require reconciliation')
            if new and (new[0].get('image') or {}).get('ref') not in (None, image):
                raise ValueError('Concurrent Render deployments require reconciliation')
        service_state, _ = self.service(service)
        if service_state['suspended'] == 'suspended':
            if service_state.get('imagePath') != image:
                if pending.get('requested') or pending.get('deploy_id'):
                    raise ValueError('Suspended Render service points to another image')
                service_state = self._patch_service_image(service, service_state, image)
            self.set_suspended(service, False)
            if 'deploy_id' not in pending:
                new = new_deploys()
                if new and not pending.get('requested'):
                    raise ValueError('Concurrent Render deployments require reconciliation')
        if 'deploy_id' not in pending:
            if not new:
                if self.environment(service) != settings:
                    raise ValueError('Render environment drift before deployment request')
                pending['requested'] = True
                ledger.write(phase_name, pending)
                new = [self.api(path + '/deploys', {'imageUrl': image})]
            pending['deploy_id'] = new[0]['id']
            ledger.write(phase_name, pending)
        deploy_id = pending['deploy_id']
        if not re.fullmatch(DEPLOY_ID, deploy_id):
            raise ValueError('Invalid Render deployment ID')
        until = time.monotonic() + 900
        while time.monotonic() < until:
            deploy = self.api(path + '/deploys/' + deploy_id)
            if deploy['status'] not in ACTIVE:
                validate_deploy(deploy, deploy_id, image)
                self.assert_live(service, deploy_id, image, settings)
                return deploy_id
            time.sleep(5)
        raise ValueError('Render deploy did not become live')

    def assert_live(self, service, deploy_id, image, settings):
        live = [item for item in self.current(service) if item['status'] == 'live']
        if len(live) != 1 or self.environment(service) != settings:
            raise ValueError('Expected one live Render deployment with the configured runtime')
        validate_deploy(live[0], deploy_id, image)

    def set_suspended(self, service, suspended):
        path = f'/services/{service}/'
        current, _ = self.service(service)
        state = 'suspended' if suspended else 'not_suspended'
        if current['suspended'] != state:
            self.api(path + ('suspend' if suspended else 'resume'), method='POST')
        until = time.monotonic() + 120
        while time.monotonic() < until:
            if self.service(service)[0]['suspended'] == state:
                return
            time.sleep(3)
        raise ValueError('Render did not reach the requested suspension state')


class Smoke:
    def __init__(self, origin):
        self.origin = origin
        self.opener = urllib.request.build_opener(
            NoRedirect(),
            urllib.request.HTTPSHandler(context=tls_context()),
            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),
        )

    def call(self, path, expected, *, payload=None, headers=None, method=None, origin=None, return_status=False):
        data = None if payload is None else json.dumps(payload).encode()
        req = urllib.request.Request((origin or self.origin) + path, data=data, method=method,
                                     headers={'Content-Type': 'application/json'} | (headers or {}))
        try:
            response = self.opener.open(req, timeout=20)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            if response.status not in expected:
                raise ValueError(f'Render smoke request returned unexpected HTTP {response.status}')
            if return_status:
                return response.status
            raw = response.read(1024 * 1024)
            return response.headers, json.loads(raw) if raw and 'json' in response.headers.get('Content-Type', '') else None

    def ready(self, *, expected_status=None):
        self.call('/health/live', {200})
        _, body = self.call('/health/ready', {200})
        if expected_status is not None:
            if not isinstance(body, dict) or body.get('status') != expected_status:
                raise ValueError(
                    f'Render /health/ready returned unexpected status (expected {expected_status})'
                )

    def wait_ready(self, *, expected_status=None):
        deadline = time.monotonic() + 180
        while True:
            try:
                self.ready(expected_status=expected_status)
                return
            except (ValueError, OSError):
                if time.monotonic() >= deadline:
                    raise ValueError('Render edge readiness timed out') from None
                time.sleep(4)

    def edge(self, *, require_strict_csp=False):
        self.wait_ready()
        headers, _ = self.call('/', {200})
        validate_ingress_headers(headers, require_strict_csp=require_strict_csp)
        self.call('/openapi/v1.json', {404})
        problem_headers, problem = self.call('/api/v1/auth/login', {400}, payload={'username': '', 'password': ''})
        if (problem_headers.get('Content-Type', '').split(';', 1)[0] != 'application/problem+json'
                or not isinstance(problem, dict) or problem.get('status') != 400
                or problem.get('title') != 'Invalid login input'
                or set(problem) - {'type', 'title', 'status', 'code', 'correlationId', 'traceId'}
                or problem.get('code', 'http_400') != 'http_400'
                or any(not isinstance(problem[key], str) or not re.fullmatch(r'[0-9A-Za-z:._-]{1,128}', problem[key])
                       for key in ('correlationId', 'traceId') if key in problem)
                or problem.get('type') not in (None, 'about:blank', 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
                                              'https://www.rfc-editor.org/rfc/rfc9110#section-15.5.1')):
            raise ValueError('Render returned unexpected or unsanitized ProblemDetails')
        redirect, _ = self.call('/', {301, 302, 307, 308}, origin=self.origin.replace('https:', 'http:', 1))
        if redirect.get('Location', '').rstrip('/') != self.origin:
            raise ValueError('Render HTTP edge did not redirect to its HTTPS origin')
        self.call('/', {400, 403, 404, 421}, headers={'Host': 'rejected.invalid'})
        self.call('/api/v1/auth/me', {401}, headers={
            'X-Forwarded-Proto': 'http', 'X-Forwarded-For': '192.0.2.1', 'X-Forwarded-Host': 'rejected.invalid'})

    def authenticate(self, accounts, *, qa=False):
        login = '/api/v1/auth/login'
        logout = '/api/v1/auth/logout'
        auth = []
        self.call('/api/v1/tickets', {401})
        for name, password in accounts.items():
            creds = dict(username=name, password=password)
            _, session = self.call(login, {200}, payload=creds)
            headers = {'Authorization': 'Bearer ' + session['accessToken']}
            self.call('/api/v1/auth/me', {200}, headers=headers)
            self.call('/api/v1/assets', {403}, method='POST', payload={}, headers=headers)
            auth.append(headers)
        if qa:
            first, second = auth
            first = first | {'Idempotency-Key': 'goldtech-edge-qa-v1'}
            _, ticket = self.call('/api/v1/tickets', {201}, payload={
                'title': 'Fictional edge QA', 'description': 'Synthetic staging authorization probe'}, headers=first)
            self.call('/api/v1/tickets/' + ticket['id'], {404}, headers=second)
        for headers in auth:
            self.call(logout, {204}, payload={}, headers=headers)
            self.call('/api/v1/auth/me', {401}, headers=headers)
        name, password = next(iter(accounts.items()))
        creds = dict(username=name, password=password, useCookies=True)
        self.call(login, {403}, payload=creds, headers={'Origin': 'https://rejected.invalid'})
        cookies, _ = self.call(login, {200}, payload=creds, headers={'Origin': self.origin})
        cookie = cookies.get('Set-Cookie', '').lower()
        if any(field not in cookie for field in ('__host-goldtech=', 'secure', 'httponly', 'samesite=strict', 'path=/')):
            raise ValueError('Render session cookie security attributes differ from the reviewed policy')
        self.call(logout, {400, 403}, payload={}, headers={'Origin': self.origin})
        _, csrf = self.call('/api/v1/auth/csrf', {200})
        self.call(logout, {204}, payload={}, headers={'Origin': self.origin, 'X-CSRF-TOKEN': csrf['token']})
        self.call('/api/v1/auth/me', {401})

    def rate_limit(self):
        for i in range(61):
            status = self.call('/api/v1/auth/login', {400, 429}, payload={}, headers={
                'X-Forwarded-For': f'192.0.2.{i + 1}'}, return_status=True)
            if status == 429:
                return
        raise ValueError('Render shared login rate limit did not activate')
