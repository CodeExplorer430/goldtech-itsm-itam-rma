"""Maintenance barrier contract validation and environment variable serialization."""
from datetime import datetime
import hashlib
import json
from pathlib import Path
import re

from infra.cloud import populated_backup as backup
from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.populated_preflight import target_digest, validate_manifest

CONTRACT_PREFIX = b'goldtech-populated-barrier-v1\0'
DATABASE = 'goldtech_synthetic'
OWNER = 'goldtech_synthetic_owner'
RUNTIME = 'goldtech_runtime'
ALLOWED_OPERATIONS = frozenset({
    'read_ticket', 'record_work_log', 'verify_diagnosis', 'read_asset', 'read_rma',
})
CONTRACT_FIELDS = frozenset({
    'version', 'target_sha256', 'service_id', 'database', 'owner_role', 'runtime_role',
    'max_duration_seconds', 'canary_accounts', 'canary_ticket_ids', 'allowed_canary_operations',
    'deny_ordinary_login', 'deny_unrelated_writes', 'rbac_csrf_enforced', 'fail_closed_on_expiry',
})
_UUID_RE = re.compile(r'^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$')
_EMAIL_RE = re.compile(r'^[a-z0-9._-]+@goldtech\.example$')


def _parse_instant(value):
    if not isinstance(value, str):
        raise ValueError('Barrier timestamp missing')
    try:
        instant = datetime.fromisoformat(value.replace('Z', '+00:00'))
    except ValueError:
        raise ValueError('Invalid barrier timestamp') from None
    if instant.tzinfo is None:
        raise ValueError('Barrier timestamp must include timezone')
    return instant


def validate_contract(contract):
    """Validate and return the deterministic SHA-256 digest of a barrier contract."""
    if not isinstance(contract, dict) or set(contract) != CONTRACT_FIELDS:
        raise ValueError('Require the exact maintenance barrier contract fields')
    if (type(contract['version']) is not int or contract['version'] != 1
            or not isinstance(contract['target_sha256'], str)
            or not re.fullmatch(r'[0-9a-f]{64}', contract['target_sha256'])
            or not isinstance(contract['service_id'], str)
            or not re.fullmatch(r'srv-[a-z0-9]+', contract['service_id'])
            or contract['database'] != DATABASE
            or contract['owner_role'] != OWNER
            or contract['runtime_role'] != RUNTIME
            or type(contract['max_duration_seconds']) is not int
            or not 60 <= contract['max_duration_seconds'] <= 14400
            or contract['deny_ordinary_login'] is not True
            or contract['deny_unrelated_writes'] is not True
            or contract['rbac_csrf_enforced'] is not True
            or contract['fail_closed_on_expiry'] is not True):
        raise ValueError('Invalid maintenance barrier contract')
    accounts = contract['canary_accounts']
    tickets = contract['canary_ticket_ids']
    ops = contract['allowed_canary_operations']
    if (not isinstance(accounts, list) or not accounts or accounts != sorted(set(accounts))
            or any(not isinstance(a, str) or not _EMAIL_RE.fullmatch(a) for a in accounts)
            or not isinstance(tickets, list) or not tickets or tickets != sorted(set(tickets))
            or any(not isinstance(t, str) or not _UUID_RE.fullmatch(t) for t in tickets)
            or not isinstance(ops, list) or not ops or ops != sorted(set(ops))
            or any(not isinstance(op, str) or op not in ALLOWED_OPERATIONS for op in ops)):
        raise ValueError('Invalid scoped canary policy in maintenance barrier contract')
    return hashlib.sha256(CONTRACT_PREFIX + canonical(contract)).hexdigest()


def contract_digest(contract):
    return validate_contract(contract)


def read_contract(path):
    with backup.open_private_input(Path(path)) as file:
        raw = file.read(65537)
    if len(raw) > 65536:
        raise ValueError('Barrier contract is too large')
    contract = json.loads(raw, object_pairs_hook=unique_fields)
    return contract, validate_contract(contract)


def barrier_env_vars(contract, mode, expires_at):
    """Build exact Render environment variables for server-side MaintenanceBarrierMiddleware."""
    validate_contract(contract)
    _parse_instant(expires_at)
    if mode == 'closed':
        return {
            'MaintenanceBarrier__Mode': 'closed',
            'MaintenanceBarrier__ExpiresAt': expires_at,
        }
    if mode == 'canary':
        return {
            'MaintenanceBarrier__Mode': 'canary',
            'MaintenanceBarrier__ExpiresAt': expires_at,
            'MaintenanceBarrier__CanaryAccounts': ','.join(contract['canary_accounts']),
            'MaintenanceBarrier__CanaryTicketIds': ','.join(contract['canary_ticket_ids']),
            'MaintenanceBarrier__AllowedOperations': ','.join(contract['allowed_canary_operations']),
        }
    raise ValueError('Unsupported server-side maintenance barrier mode')


def strip_barrier_env_vars(environment):
    return {
        k: v for k, v in environment.items()
        if not k.replace('__', ':').casefold().startswith('maintenancebarrier:')
    }


def _bind_contract(contract, manifest):
    validate_manifest(manifest)
    digest = validate_contract(contract)
    if (digest != manifest['barrier_contract_sha256']
            or contract['target_sha256'] != target_digest(manifest)
            or contract['service_id'] != manifest['service']):
        raise ValueError('Maintenance barrier contract does not match the approved release')
    return digest


def validate_canary_request(contract, *, account, ticket_id, operation,
                            authenticated_session=True, csrf_verified=True):
    """Enforce scoped synthetic acceptance rules while barrier is in canary mode."""
    validate_contract(contract)
    if authenticated_session is not True or csrf_verified is not True:
        raise ValueError('Canary operations require pre-issued authenticated session and CSRF/RBAC enforcement')
    if account not in contract['canary_accounts']:
        raise ValueError('Account is outside the designated synthetic canary scope')
    if ticket_id not in contract['canary_ticket_ids']:
        raise ValueError('Ticket is outside the designated synthetic canary scope')
    if operation not in contract['allowed_canary_operations']:
        raise ValueError('Operation is not approved for scoped canary acceptance')
