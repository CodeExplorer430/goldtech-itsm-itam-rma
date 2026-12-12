"""Recovery-plan, scan-report, and provider-inventory helpers for populated releases."""
import hashlib
import json
import os
from pathlib import Path
import re

from infra.cloud import populated_backup as backup
from infra.cloud import populated_preflight as preflight
from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.registry_release import DIGEST, REGISTRY
from infra.cloud.release import REPO, request

RECOVERY_PREFIX = b'goldtech-populated-recovery-v1\0'
RECOVERY_FIELDS = frozenset({
    'version', 'target_sha256', 'mode', 'incompatible_image',
    'recovery_image', 'recovery_config_digest', 'forward_fix_sha',
    'prior_backup_is_zero_loss', 'allow_down_migration',
    'preserve_migrated_data', 'preserve_post_cutover_records',
    'schema_compatible',
})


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
        digests = (report.get('Metadata') or {}).get('RepoDigests')
        if not isinstance(digests, list) or image not in digests:
            raise ValueError('Image scan report is not bound to the candidate image digest')
    for group in report['Results']:
        if not isinstance(group, dict) or not group.get('Target'):
            raise ValueError('Malformed Trivy result target')
        if group.get('Secrets'):
            raise ValueError('Release-blocking secret finding in Trivy report')
        for vuln in group.get('Vulnerabilities') or []:
            if not isinstance(vuln, dict) or vuln.get('Severity') not in ('UNKNOWN', 'LOW', 'MEDIUM', 'HIGH', 'CRITICAL'):
                raise ValueError('Malformed Trivy vulnerability finding')
            if vuln['Severity'] in ('HIGH', 'CRITICAL'):
                raise ValueError('Release-blocking HIGH/CRITICAL vulnerability in Trivy report')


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
