"""Read-only identity and evidence checks for a populated staging release.

These checks alone do not authorize migration, deploy an image, or prove that a
claimed rehearsal occurred. The incremental operator must verify those actions.
"""
import argparse
from datetime import datetime, timezone
import hashlib
import hmac
import json
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import urlsplit

from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import fresh, unique_fields, validate_migrations
from infra.cloud.populated_backup import open_private_input
from infra.cloud.registry_release import DIGEST, REGISTRY
from infra.cloud.release import REPO

OWNER = 'CodeExplorer430'
ISSUE = 'https://api.github.com/repos/' + REPO + '/issues/43'
PREFIX = b'goldtech-populated-release-v1\0'
FIELDS = frozenset({
    'version', 'nonce', 'project', 'branch', 'parent_branch', 'database', 'workspace', 'service', 'current_deploy',
    'source_sha', 'reviewed_head', 'reviewed_pr', 'current_image', 'candidate_image',
    'image_config_digest', 'expected_migrations', 'rehearsal_sha256', 'image_scan_sha256',
    'dependency_scan_sha256', 'barrier_contract_sha256', 'recovery_plan_sha256',
})
REHEARSAL_CHECKS = (
    'full_backup_restored', 'ownership_and_acls_restored', 'roles_restored',
    'post_restore_invalidation_verified',
    'original_rows_preserved', 'sequences_preserved', 'runtime_privileges_verified',
    'maintenance_barrier_verified', 'scoped_canary_verified', 'forward_recovery_verified',
    'failed_migration_verified', 'failed_deployment_verified', 'failed_readiness_verified',
    'failed_acceptance_verified', 'partial_grant_drift_verified', 'unknown_provider_outcome_verified',
)


NON_RUNTIME_DOC_PATTERNS = (
    re.compile(r'^README\.md$'),
    re.compile(r'^CHANGELOG\.md$'),
    re.compile(r'^docs/security/audit-[0-9]{4}-[0-9]{2}-[0-9]{2}\.md$'),
    re.compile(r'^docs/security/remediation-[0-9]{4}-[0-9]{2}-[0-9]{2}\.md$'),
    re.compile(r'^docs/security/post-remediation-audit\.md$'),
    re.compile(r'^docs/operations/[a-z0-9][a-z0-9._-]*\.md$'),
    re.compile(r'^specs/[0-9]{3}-[a-z0-9-]+/[a-z0-9._-]+\.md$'),
)


def _matches(value, pattern):
    return isinstance(value, str) and re.fullmatch(pattern, value) is not None


def _is_non_runtime_doc(path):
    if not isinstance(path, str) or not path or '..' in path.split('/'):
        return False
    return any(pattern.fullmatch(path) for pattern in NON_RUNTIME_DOC_PATTERNS)


def validate_manifest(manifest):
    if not isinstance(manifest, dict) or set(manifest) != FIELDS:
        raise ValueError('Require the exact populated-release manifest fields')
    patterns = {
        'nonce': r'[0-9a-f]{64}',
        'project': r'[a-z0-9]+(?:-[a-z0-9]+)+',
        'branch': r'br-[a-z0-9]+(?:-[a-z0-9]+)*',
        'parent_branch': r'br-[a-z0-9]+(?:-[a-z0-9]+)*',
        'workspace': r'(?:tea|usr|ws)-[a-z0-9]+',
        'service': r'srv-[a-z0-9]+',
        'current_deploy': r'dep-[a-z0-9]+',
        'source_sha': r'[0-9a-f]{40}',
        'reviewed_head': r'[0-9a-f]{40}',
        'current_image': re.escape(REGISTRY) + '@' + DIGEST,
        'candidate_image': re.escape(REGISTRY) + '@' + DIGEST,
        'image_config_digest': DIGEST,
        'rehearsal_sha256': r'[0-9a-f]{64}',
        'image_scan_sha256': r'[0-9a-f]{64}',
        'dependency_scan_sha256': r'[0-9a-f]{64}',
        'barrier_contract_sha256': r'[0-9a-f]{64}',
        'recovery_plan_sha256': r'[0-9a-f]{64}',
    }
    if (type(manifest['version']) is not int or manifest['version'] != 1
            or type(manifest['reviewed_pr']) is not int or manifest['reviewed_pr'] < 1
            or manifest['database'] != 'goldtech_synthetic'
            or any(not _matches(manifest[k], pattern) for k, pattern in patterns.items())
            or manifest['branch'] == manifest['parent_branch']
            or manifest['current_image'] == manifest['candidate_image']):
        raise ValueError('Invalid populated-release manifest')
    validate_migrations(manifest['expected_migrations'])
    return hashlib.sha256(PREFIX + canonical(manifest)).hexdigest()


def read_manifest(path):
    with open_private_input(Path(path)) as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError('Release manifest is too large')
    manifest = json.loads(raw, object_pairs_hook=unique_fields)
    return manifest, validate_manifest(manifest)


def target_digest(manifest):
    value = canonical({k: manifest[k] for k in ('project', 'branch', 'database')})
    return hashlib.sha256(b'goldtech-populated-target-v1\0' + bytes.fromhex(manifest['nonce']) + value).hexdigest()


def release_lines(manifest, commitment):
    return [
        'Goldtech populated staging release personally approved',
        'release_commitment=' + commitment,
        'source_sha=' + manifest['source_sha'],
        'reviewed_head=' + manifest['reviewed_head'],
    ]


def validate_owner_issue_approval(comment, expected_lines, comments, comments_complete, *,
                                  issue_url=ISSUE, owner=OWNER, label='release'):
    """Validate an unedited, exact-body owner attestation with full-pagination revocation checks."""
    if (not isinstance(comment, dict) or comment.get('issue_url') != issue_url
            or not isinstance(comment.get('user'), dict)
            or comment['user'].get('login') != owner
            or comment.get('author_association') != 'OWNER'
            or type(comment.get('id')) is not int or comment['id'] < 1
            or not isinstance(comment.get('body'), str)
            or comment['body'].strip() != '\n'.join(expected_lines)
            or not isinstance(comments, list) or comments_complete is not True):
        raise ValueError(f'Require the owner {label} attestation for this exact bundle')
    created = _instant(comment.get('created_at'))
    if _instant(comment.get('updated_at')) != created:
        raise ValueError(f'An edited {label} approval must be replaced')
    for item in comments:
        if (not isinstance(item, dict) or type(item.get('id')) is not int or item['id'] < 1
                or not isinstance(item.get('user'), dict)
                or not isinstance(item['user'].get('login'), str) or not item['user']['login']):
            raise ValueError('Invalid approval comment inventory')
        at, updated = _instant(item.get('created_at')), _instant(item.get('updated_at'))
        if (item['user']['login'] == owner and item['id'] != comment['id']
                and (at > created or (at == created and item['id'] > comment['id']) or updated > created)):
            raise ValueError(f'A later owner comment requires renewed {label} approval')


def validate_release_approval(comment, manifest, commitment, comments, comments_complete):
    if validate_manifest(manifest) != commitment:
        raise ValueError('Release commitment does not match the private manifest')
    validate_owner_issue_approval(
        comment, release_lines(manifest, commitment), comments, comments_complete,
        issue_url=ISSUE, owner=OWNER, label='release',
    )


def _instant(value):
    if not isinstance(value, str):
        raise ValueError('Review timestamp missing')
    try:
        instant = datetime.fromisoformat(value.replace('Z', '+00:00'))
    except ValueError:
        raise ValueError('Invalid review timestamp') from None
    if instant.tzinfo is None:
        raise ValueError('Review timestamp must include a timezone')
    return instant


def schema_lines(manifest):
    return ['Goldtech schema/auth review personally approved',
            'reviewed_pr=' + str(manifest['reviewed_pr']),
            'reviewed_head=' + manifest['reviewed_head']]


def validate_schema_review(pull, reviews, approval, comments, inventories_complete, manifest):
    if (not isinstance(pull, dict) or pull.get('number') != manifest['reviewed_pr']
            or pull.get('state') != 'closed' or pull.get('merged') is not True
            or (pull.get('base') or {}).get('ref') != 'main'
            or (pull.get('head') or {}).get('sha') != manifest['reviewed_head']
            or not isinstance(reviews, list) or not isinstance(comments, list) or inventories_complete is not True):
        raise ValueError('Reviewed pull request does not match the release')
    merged = _instant(pull.get('merged_at'))
    if (not isinstance(approval, dict) or approval.get('issue_url') != ISSUE
            or (approval.get('user') or {}).get('login') != OWNER or approval.get('author_association') != 'OWNER'
            or type(approval.get('id')) is not int or approval['id'] < 1
            or not isinstance(approval.get('body'), str) or approval['body'].strip() != '\n'.join(schema_lines(manifest))):
        raise ValueError('Require the exact owner schema/auth attestation')
    approved = _instant(approval.get('created_at'))
    if approved >= merged or _instant(approval.get('updated_at')) != approved:
        raise ValueError('Schema/auth attestation must be unedited and precede the merge')
    for item in comments:
        if (not isinstance(item, dict) or type(item.get('id')) is not int
                or not isinstance((item.get('user') or {}).get('login'), str)):
            raise ValueError('Invalid schema approval comment inventory')
        at, updated = _instant(item.get('created_at')), _instant(item.get('updated_at'))
        if (item['user']['login'] == OWNER and item['id'] != approval['id'] and at < merged
                and (at > approved or (at == approved and item['id'] > approval['id']) or updated > approved)):
            raise ValueError('A later owner comment requires renewed schema/auth approval')
    latest, seen = {}, set()
    for review in reviews:
        if not isinstance(review, dict):
            raise ValueError('Invalid review inventory')
        if review.get('state') == 'PENDING':
            continue
        if review.get('state') not in ('APPROVED', 'CHANGES_REQUESTED', 'DISMISSED', 'COMMENTED'):
            raise ValueError('Unknown review state')
        login = (review.get('user') or {}).get('login')
        if (not isinstance(login, str) or not login or type(review.get('id')) is not int
                or review['id'] < 1 or review['id'] in seen):
            raise ValueError('Invalid review identity')
        seen.add(review['id'])
        at = _instant(review.get('submitted_at'))
        if login == OWNER and at >= approved:
            raise ValueError('A later owner review requires renewed schema/auth approval')
        if review['state'] == 'COMMENTED':
            continue
        order = (at, review['id'])
        if login not in latest or order > latest[login][0]:
            latest[login] = (order, review)
    if any(item[1].get('state') == 'CHANGES_REQUESTED' for item in latest.values()):
        raise ValueError('An unresolved review requests changes')


def validate_rehearsal_claims(proof, manifest, commitment, *, require_neon_mode=False):
    # These are claims only; the operator must authenticate and inspect the underlying evidence.
    if commitment != validate_manifest(manifest):
        raise ValueError('Release commitment mismatch')
    expected = {
        'lane': 'populated-disposable', 'source_sha': manifest['source_sha'],
        'candidate_image': manifest['candidate_image'],
        'image_config_digest': manifest['image_config_digest'],
        'target_sha256': target_digest(manifest),
        'expected_migrations_sha256': hashlib.sha256(canonical(manifest['expected_migrations'])).hexdigest(),
        'barrier_contract_sha256': manifest['barrier_contract_sha256'],
        'recovery_plan_sha256': manifest['recovery_plan_sha256'],
    }
    if (not isinstance(proof, dict) or any(type(proof.get(k)) is not type(v) or proof[k] != v for k, v in expected.items())
            or any(proof.get(name) is not True for name in REHEARSAL_CHECKS)):
        raise ValueError('Populated rehearsal claims do not match the release')
    mode = proof.get('mode')
    if mode not in ('neon-branch', 'local-pg18'):
        raise ValueError('Populated rehearsal mode must be neon-branch or local-pg18')
    if require_neon_mode and mode != 'neon-branch':
        raise ValueError('Durable populated release requires a disposable neon-branch rehearsal')
    expected_exec = manifest['candidate_image'] if mode == 'neon-branch' else 'local-pg18-sql'
    if proof.get('executed_image') != expected_exec:
        raise ValueError('Populated rehearsal executed image does not match rehearsal mode')
    fresh(proof.get('created_at'), datetime.now(timezone.utc))


def verify_rehearsal_envelope(ledger, manifest, *, require_neon_mode=False):
    # Authentication and a matching checksum do not prove the claimed actions occurred.
    with open_private_input(ledger.directory / 'populated-rehearsal.json') as file:
        raw = file.read(65537)
    if len(raw) > 65536 or hashlib.sha256(raw).hexdigest() != manifest['rehearsal_sha256']:
        raise ValueError('Rehearsal envelope does not match the approved digest')
    envelope = json.loads(raw, object_pairs_hook=unique_fields)
    if not isinstance(envelope, dict) or set(envelope) != {'record', 'mac'}:
        raise ValueError('Invalid rehearsal envelope')
    record, signature = envelope['record'], envelope['mac']
    if (not isinstance(record, dict) or not isinstance(signature, str)
            or not hmac.compare_digest(signature, ledger.mac('populated-rehearsal', record))):
        raise ValueError('Rehearsal envelope authentication failed')
    validate_rehearsal_claims(record, manifest, validate_manifest(manifest), require_neon_mode=require_neon_mode)
    return record


def validate_runtime_connection(connection, expected_host, expected_database):
    if not isinstance(connection, str) or not connection or any(c in connection for c in '\"\'\\\r\n'):
        raise ValueError('Unsupported runtime connection format')
    aliases = {'server': 'host', 'datasource': 'host', 'userid': 'username', 'user': 'username',
               'initialcatalog': 'database', 'pwd': 'password'}
    allowed = {'host', 'port', 'database', 'username', 'password', 'sslmode', 'channelbinding',
               'gssencryptionmode', 'includeerrordetail', 'trustservercertificate'}
    fields = {}
    for segment in connection.split(';'):
        if not segment.strip():
            continue
        if '=' not in segment:
            raise ValueError('Unsupported runtime connection format')
        key, value = segment.split('=', 1)
        key = re.sub(r'[\s_]+', '', key).casefold()
        key = aliases.get(key, key)
        if key not in allowed or key in fields:
            raise ValueError('Ambiguous runtime connection')
        value = value.strip()
        fields[key] = value
    pooler = expected_host.replace('.', '-pooler.', 1)
    if (fields.get('host', '').casefold() not in (expected_host.casefold(), pooler.casefold())
            or fields.get('database') != expected_database
            or fields.get('username') != 'goldtech_runtime' or not fields.get('password')
            or fields.get('port', '5432') != '5432'
            or fields.get('sslmode', '').casefold() != 'verifyfull'
            or fields.get('channelbinding', '').casefold() != 'require'
            or fields.get('gssencryptionmode', '').casefold() != 'disable'
            or fields.get('includeerrordetail', 'false').casefold() != 'false'
            or fields.get('trustservercertificate', 'false').casefold() != 'false'):
        raise ValueError('Runtime connection does not match the approved target and TLS policy')


def verify_reviewed_source(root, reviewed_head, merge_commit, source_sha):
    if any(not _matches(value, r'[0-9a-f]{40}') for value in (reviewed_head, merge_commit, source_sha)):
        raise ValueError('Require exact reviewed and release revisions')
    try:
        ancestor = subprocess.run(
            ['git', '-C', str(root), 'merge-base', '--is-ancestor', merge_commit, source_sha],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=30,
        )
        if ancestor.returncode:
            raise ValueError('Current source does not descend from the reviewed merge commit')
        diff = subprocess.run(
            ['git', '-C', str(root), 'diff', '--name-only', '-z', reviewed_head, source_sha],
            capture_output=True, timeout=30, check=True,
        )
    except (subprocess.SubprocessError, OSError):
        raise ValueError('Current source does not contain the exact reviewed backend') from None
    changed = [entry.decode('utf-8', errors='strict') for entry in diff.stdout.split(b'\x00') if entry]
    disallowed = [path for path in changed if not _is_non_runtime_doc(path)]
    if disallowed:
        raise ValueError('Current source modifies release-affecting files outside the reviewed revision')


def validate_neon_target(manifest, project, branch, database, endpoints):
    if (not isinstance(project, dict) or project.get('id') != manifest['project'] or project.get('pg_version') != 18
            or not isinstance(branch, dict) or branch.get('id') != manifest['branch']
            or branch.get('parent_id') != manifest['parent_branch'] or branch.get('default') is not False
            or branch.get('expires_at') is not None or branch.get('current_state') != 'ready'
            or not isinstance(database, dict)
            or database.get('branch_id') != manifest['branch'] or database.get('name') != manifest['database']
            or database.get('owner_name') != 'goldtech_synthetic_owner' or not isinstance(endpoints, list)):
        raise ValueError('Neon target does not match the approved populated branch')
    matching = [item for item in endpoints if isinstance(item, dict) and item.get('type') == 'read_write'
                and item.get('project_id') == manifest['project'] and item.get('branch_id') == manifest['branch']]
    if (len(matching) != 1 or not _matches(matching[0].get('host'), r'ep-[a-z0-9-]+(?:\.[a-z0-9-]+)+\.neon\.tech')
            or matching[0]['host'].split('.')[0].endswith('-pooler')):
        raise ValueError('Expected one direct endpoint on the approved Neon branch')
    return matching[0]['host']


def validate_render_target(manifest, endpoint, service, environment, deployments, inventory):
    if (not isinstance(service, dict) or not isinstance(environment, dict)
            or not isinstance(deployments, list) or not isinstance(inventory, dict)):
        raise ValueError('Invalid Render inventory')
    normalized = {}
    for key, value in environment.items():
        if not isinstance(key, str) or not isinstance(value, str):
            raise ValueError('Invalid Render environment')
        name = key.replace('__', ':').casefold()
        if name in normalized:
            raise ValueError('Ambiguous Render environment')
        normalized[name] = value
    details = service.get('serviceDetails') or {}
    origin = urlsplit(details.get('url', ''))
    if (service.get('id') != manifest['service'] or service.get('ownerId') != manifest['workspace']
            or service.get('type') != 'web_service' or service.get('autoDeploy') != 'no'
            or service.get('suspended') != 'not_suspended' or service.get('imagePath') != manifest['current_image']
            or details.get('plan') != 'free' or details.get('runtime') != 'image'
            or type(details.get('numInstances')) is not int or details['numInstances'] != 1
            or details.get('healthCheckPath') != '/health/ready' or details.get('disk') or details.get('preDeployCommand')
            or (details.get('envSpecificDetails') or {}).get('dockerCommand')
            or origin.scheme != 'https' or not _matches(origin.hostname, r'[a-z0-9-]+\.onrender\.com')
            or origin.username or origin.password or origin.port or origin.path not in ('', '/') or origin.query or origin.fragment
            or normalized.get('renderingress:host') != origin.hostname
            or normalized.get('aspnetcore_environment') != 'Staging'
            or normalized.get('ai:enabled', '').casefold() != 'false'
            or normalized.get('ai:allowexternalsynthetic', '').casefold() != 'false'
            or normalized.get('ai:syntheticdataonly', '').casefold() != 'false'
            or any(k.startswith(('stagingproxy:', 'maintenancebarrier:'))
                   or k in ('dotnet_startup_hooks', 'complus_startup_hooks', 'ld_preload')
                   for k in normalized)):
        raise ValueError('Render service does not match the approved populated target')
    if (any(inventory.get(key) is not True for key in ('deployments_complete', 'domains_complete',
            'environment_groups_complete', 'secret_files_complete'))
            or any(inventory.get(key) != [] for key in ('domains', 'linked_environment_groups', 'secret_files'))):
        raise ValueError('Render inventory is incomplete or contains unsupported configuration')
    validate_runtime_connection(normalized.get('connectionstrings:database'), endpoint, manifest['database'])
    live = [item for item in deployments if isinstance(item, dict) and item.get('status') == 'live']
    terminal = {'live', 'deactivated', 'build_failed', 'update_failed', 'canceled', 'pre_deploy_failed'}
    if (len(live) != 1 or any(not isinstance(item, dict) or item.get('status') not in terminal for item in deployments)
            or live[0].get('id') != manifest['current_deploy']
            or (live[0].get('image') or {}).get('ref') != manifest['current_image']
            or (live[0].get('image') or {}).get('sha') != manifest['current_image'].split('@')[1]):
        raise ValueError('Current Render deployment does not match the approved image')


def validate_history(history, manifest):
    if not isinstance(history, list) or history != manifest['expected_migrations']:
        raise ValueError('Current migration history does not match the approved baseline')


def confirm_release(provided, commitment):
    if not isinstance(provided, str) or not hmac.compare_digest(provided, commitment):
        raise ValueError('Operator must confirm the exact release commitment')


def main():
    parser = argparse.ArgumentParser(description='Compute a private populated-release manifest commitment; does not authorize release.')
    parser.add_argument('--manifest', required=True, type=Path)
    args = parser.parse_args()
    try:
        _, commitment = read_manifest(args.manifest)
    except (ValueError, TypeError, OSError):
        print('Invalid or inaccessible private release manifest.', file=sys.stderr)
        return 1
    print(json.dumps({'release_commitment': commitment, 'authorized': False, 'scope': 'manifest_only'}))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
