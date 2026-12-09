"""Retrieve migration evidence from the repository's authenticated Actions API."""
import hashlib
import io
import json
import os
import re
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from datetime import datetime, timedelta, timezone

from infra.cloud.release import NoRedirect, REPO, request

BASE = 'https://api.github.com/repos/' + REPO
WORKFLOW = 'staging-migrate.yml'
LIMIT = 65536


def api(path):
    return request(BASE + path, os.environ['GH_TOKEN'])


def download_archive(artifact_id):
    opener = urllib.request.build_opener(NoRedirect())
    req = urllib.request.Request(f'{BASE}/actions/artifacts/{artifact_id}/zip',
                                 headers={'Authorization': 'Bearer ' + os.environ['GH_TOKEN']})
    try:
        with opener.open(req, timeout=15):
            raise ValueError('Expected a GitHub artifact download redirect')
    except urllib.error.HTTPError as error:
        if error.code != 302:
            raise
        location = error.headers.get('Location', '')
        error.close()
    url = urllib.parse.urlsplit(location)
    if (url.scheme != 'https' or url.username or url.password or url.port not in (None, 443)
            or not re.fullmatch(r'productionresultssa[0-9]+\.blob\.core\.windows\.net',
                                url.hostname or '')):
        raise ValueError('Unexpected GitHub artifact storage origin')
    with opener.open(location, timeout=15) as response:
        return response.read(LIMIT + 1)


def require_fields(record, fields):
    if not isinstance(record, dict) or any(
        type(record.get(key)) is not type(value) or record[key] != value
        for key, value in fields.items()
    ):
        raise ValueError('Migration evidence identity or result does not match')


def fresh(timestamp, now):
    if not isinstance(timestamp, str):
        raise ValueError('Missing migration evidence timestamp')
    instant = datetime.fromisoformat(timestamp.replace('Z', '+00:00'))
    if instant.tzinfo is None:
        raise ValueError('Migration evidence timestamp must include a timezone')
    age = now - instant
    if not timedelta(0) <= age <= timedelta(hours=24):
        raise ValueError('Migration evidence timestamp is outside the release window')


def unique_fields(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError('Duplicate field in migration evidence')
    return result


def validate_migrations(ids):
    if (not isinstance(ids, list) or not ids or
            any(not isinstance(item, str) or not re.fullmatch(r'[0-9]+_[A-Za-z0-9_]+', item)
                for item in ids) or ids != sorted(set(ids))):
        raise ValueError('Require exact protected migration history')


def read_rehearsal(run_id, sha, now):
    repo = api('')['id']
    workflow = api('/actions/workflows/' + WORKFLOW)['id']
    run_path = f'/actions/runs/{run_id}'
    expected_run = dict(id=run_id, workflow_id=workflow, head_branch='main', head_sha=sha,
                        event='workflow_dispatch', status='completed', conclusion='success',
                        run_attempt=1, path='.github/workflows/' + WORKFLOW)
    run = api(run_path)
    require_fields(run, expected_run)
    for field in ('repository', 'head_repository'):
        require_fields(run[field], {'id': repo})
    fresh(run['updated_at'], now)

    result = api(run_path + '/artifacts?per_page=100')
    if result['total_count'] > 100:
        raise ValueError('Unexpected migration artifact inventory')
    artifacts = [item for item in result['artifacts'] if item['name'] == f'migration-evidence-{run_id}-1']
    if len(artifacts) != 1:
        raise ValueError('Require exactly one migration evidence artifact')
    artifact, = artifacts
    require_fields(artifact, {'expired': False})
    require_fields(artifact['workflow_run'], dict(id=run_id, repository_id=repo,
                   head_repository_id=repo, head_branch='main', head_sha=sha))
    fresh(artifact['created_at'], now)
    artifact_id = artifact['id']
    if type(artifact_id) is not int or artifact_id < 1 or not 0 < artifact['size_in_bytes'] <= LIMIT:
        raise ValueError('Unexpected migration artifact metadata')
    data = download_archive(artifact_id)
    if (len(data) != artifact['size_in_bytes'] or
            'sha256:' + hashlib.sha256(data).hexdigest() != artifact['digest']):
        raise ValueError('Migration artifact digest or size does not match')
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        if archive.namelist() != ['migration-evidence.json'] or archive.infolist()[0].file_size > LIMIT:
            raise ValueError('Unexpected migration evidence archive contents')
        if archive.infolist()[0].flag_bits & 1:
            raise ValueError('Encrypted migration evidence archives are not accepted')
        with archive.open(archive.infolist()[0]) as manifest:
            proof = json.loads(manifest.read(LIMIT + 1), object_pairs_hook=unique_fields)
    require_fields(api(run_path), expected_run)
    require_fields(api('/git/ref/heads/main')['object'], {'sha': sha})
    return proof


def verify_disposable(run_id, sha, now=None):
    if type(run_id) is not int or run_id < 1 or not re.fullmatch(r'[0-9a-f]{40}', sha):
        raise ValueError('Require a positive run ID and an exact source SHA')
    proof = read_rehearsal(run_id, sha, now or datetime.now(timezone.utc))
    require_fields(proof, dict(lane='disposable', source_sha=sha, database='goldtech_synthetic',
                              run_id=run_id, run_attempt=1, restore_verified=True,
                              runtime_grants_verified=True))
    for field, pattern in (('image_config_digest', r'sha256:[0-9a-f]{64}'),
                           ('backup_sha256', r'[0-9a-f]{64}')):
        if not isinstance(proof.get(field), str) or not re.fullmatch(pattern, proof[field]):
            raise ValueError('Missing rehearsal image or backup digest')
    validate_migrations(proof.get('migration_ids'))
    return proof


def verify(run_id, target, deployment_run_id, deployment_attempt, now=None):
    """Inputs identifying the release target come from protected caller configuration."""
    if (type(run_id) is not int or run_id < 1 or type(deployment_run_id) is not int
            or deployment_run_id < 1 or type(deployment_attempt) is not int
            or deployment_attempt != 1):
        raise ValueError('Require positive run IDs and a first deployment attempt')
    now = now or datetime.now(timezone.utc)
    patterns = {
        'source_sha': r'[0-9a-f]{40}', 'image_digest': r'sha256:[0-9a-f]{64}',
        'service_id': r'srv-[a-z0-9]+', 'project_id': r'[a-z0-9]+(?:-[a-z0-9]+)+',
        'branch_id': r'br-[a-z0-9]+(?:-[a-z0-9]+)*',
    }
    require_fields(target, {'lane': 'durable', 'database': 'goldtech_synthetic'})
    for key, pattern in patterns.items():
        if not isinstance(target.get(key), str) or not re.fullmatch(pattern, target[key]):
            raise ValueError('Missing or invalid protected migration target field')
    validate_migrations(target.get('migration_ids'))
    proof = read_rehearsal(run_id, target['source_sha'], now)
    require_fields(proof, target | dict(run_id=run_id, run_attempt=1,
                   deployment_run_id=deployment_run_id, restore_verified=True,
                   runtime_grants_verified=True))
    backup = proof.get('backup_sha256')
    if not isinstance(backup, str) or not re.fullmatch('[0-9a-f]{64}', backup):
        raise ValueError('Missing verified backup digest')
    return proof
