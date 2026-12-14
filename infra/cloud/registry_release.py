"""Verify the registry manifest bytes and the corresponding local executable image."""
import base64
import hashlib
import json
import os
import re
import urllib.parse
import urllib.request

from infra.cloud.release import NoRedirect, tls_context

PACKAGE = 'codeexplorer430/goldtech-staging'
REGISTRY = 'ghcr.io/' + PACKAGE
DIGEST = r'sha256:[a-f0-9]{64}'
MANIFESTS = ('application/vnd.oci.image.manifest.v1+json',
             'application/vnd.docker.distribution.manifest.v2+json')


def _ops():
    from infra.cloud.durable_database import ops
    return ops


def registry_get(path, authorization, accept):
    req = urllib.request.Request('https://ghcr.io' + path, headers={
        'Authorization': authorization, 'Accept': accept, 'User-Agent': 'Goldtech-local-release'})
    with urllib.request.build_opener(
        NoRedirect(), urllib.request.HTTPSHandler(context=tls_context()),
    ).open(req, timeout=30) as response:
        body = response.read(4 * 1024 * 1024 + 1)
    if len(body) > 4 * 1024 * 1024:
        raise ValueError('Registry response exceeds the release limit')
    return body


def verify_manifest(raw, digest):
    if not re.fullmatch(DIGEST, digest) or 'sha256:' + hashlib.sha256(raw).hexdigest() != digest:
        raise ValueError('Registry manifest bytes disagree with the approved digest')
    manifest = json.loads(raw)
    config = manifest['config']['digest']
    if (manifest.get('schemaVersion') != 2 or manifest.get('mediaType') not in MANIFESTS
            or not re.fullmatch(DIGEST, config)):
        raise ValueError('Expected a single-platform release image manifest')
    return config


def verify_image(image, sha):
    name, separator, digest = image.partition('@')
    if name != REGISTRY or not separator or not re.fullmatch(DIGEST, digest):
        raise ValueError('Expected the approved GHCR package pinned to its image manifest digest')
    basic = base64.b64encode(f"{os.environ['GHCR_USERNAME']}:{os.environ['GHCR_TOKEN']}".encode()).decode()
    query = urllib.parse.urlencode(dict(service='ghcr.io', scope=f'repository:{PACKAGE}:pull'))
    token = json.loads(registry_get('/token?' + query, 'Basic ' + basic, 'application/json'))['token']
    raw = registry_get(f'/v2/{PACKAGE}/manifests/{digest}', 'Bearer ' + token, ', '.join(MANIFESTS))
    config = verify_manifest(raw, digest)
    _ops().run(['docker', 'pull', '--platform', 'linux/amd64', image], 'Pull verified registry release')
    installed, = json.loads(_ops().run(['docker', 'image', 'inspect', image], 'Inspect verified executable'))
    if (installed['Id'] != config or installed['Os'] != 'linux' or installed['Architecture'] != 'amd64'
            or (installed.get('Config', {}).get('Labels') or {}).get('org.opencontainers.image.revision') != sha
            or image not in installed['RepoDigests']):
        raise ValueError('Pulled executable does not match the registry manifest and source')
    return config
