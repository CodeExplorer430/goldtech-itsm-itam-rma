"""Capture and encrypt a populated database dump and password-free role definitions.

Capture alone does not prove a consistent or restorable backup.
"""
from contextlib import contextmanager
from copy import deepcopy
import hashlib
import io
import json
import os
from pathlib import Path
import re
import selectors
import signal
import stat
import subprocess
import tarfile
import tempfile
import time

from infra.cloud.durable_evidence import canonical
from infra.cloud.migration_artifact import unique_fields
from infra.cloud.registry_release import DIGEST, REGISTRY

LIMIT = 256 * 1024 * 1024
PG_BIN = Path('/usr/lib/postgresql/18/bin')


def _binding(value):
    if (not isinstance(value, dict) or set(value) != {'target_sha256', 'source_sha', 'image'}
            or not isinstance(value['target_sha256'], str) or not re.fullmatch(r'[0-9a-f]{64}', value['target_sha256'])
            or not isinstance(value['source_sha'], str) or not re.fullmatch(r'[0-9a-f]{40}', value['source_sha'])
            or not isinstance(value['image'], str) or not re.fullmatch(re.escape(REGISTRY) + '@' + DIGEST, value['image'])):
        raise ValueError('Invalid backup release binding')


def collect_bounded(command, environment, limit, timeout):
    """Collect a bounded subprocess output in memory; suppress potentially private errors."""
    process, completed = None, False
    try:
        process = subprocess.Popen(command, env=environment, stdin=subprocess.DEVNULL,
                                   stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, bufsize=0,
                                   start_new_session=True)
        deadline = time.monotonic() + timeout
        chunks, total = [], 0
        with selectors.DefaultSelector() as selector:
            selector.register(process.stdout, selectors.EVENT_READ)
            while True:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise ValueError('Backup subprocess timed out')
                events = selector.select(remaining)
                if not events:
                    raise ValueError('Backup subprocess timed out')
                chunk = os.read(process.stdout.fileno(), min(1024 * 1024, limit + 1 - total))
                if not chunk:
                    break
                total += len(chunk)
                if total > limit:
                    raise ValueError('Backup subprocess output exceeded its limit')
                chunks.append(chunk)
        if process.wait(timeout=max(0.01, deadline - time.monotonic())):
            raise ValueError('Backup subprocess failed')
        completed = True
        return b''.join(chunks)
    except (OSError, subprocess.TimeoutExpired):
        raise ValueError('Backup subprocess did not complete') from None
    finally:
        if process is not None:
            if not completed:
                try:
                    os.killpg(process.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                process.wait()
            if process.stdout is not None:
                process.stdout.close()


def _postgres_tools():
    for path in (Path('/usr'), Path('/usr/lib'), Path('/usr/lib/postgresql'), PG_BIN.parent, PG_BIN):
        info = os.stat(path, follow_symlinks=False)
        if not stat.S_ISDIR(info.st_mode) or info.st_uid != 0 or info.st_mode & 0o022:
            raise ValueError('Untrusted PostgreSQL client directory')
    result = {}
    for name in ('pg_dump', 'pg_dumpall', 'psql'):
        path = PG_BIN / name
        info = os.stat(path, follow_symlinks=False)
        if (not stat.S_ISREG(info.st_mode) or info.st_uid != 0
                or info.st_mode & 0o022 or not info.st_mode & 0o111):
            raise ValueError('Untrusted PostgreSQL client binary')
        result[name] = str(path)
    return result


def capture(owner, manifest, provider, archive, key):
    """Capture the validated target; the caller must authenticate the provider inventory."""
    from infra.cloud.populated_preflight import target_digest, validate_manifest, validate_neon_target
    manifest, provider = deepcopy(manifest), deepcopy(provider)
    validate_manifest(manifest)
    if not isinstance(provider, dict) or set(provider) != {'project', 'branch', 'database', 'endpoints'}:
        raise ValueError('Invalid provider inventory')
    expected_host = validate_neon_target(manifest, provider['project'], provider['branch'],
                                         provider['database'], provider['endpoints'])
    binding = {'target_sha256': target_digest(manifest), 'source_sha': manifest['source_sha'],
               'image': manifest['candidate_image']}
    required = {'PGHOST', 'PGPORT', 'PGDATABASE', 'PGUSER', 'PGPASSWORD', 'PGSSLMODE',
                'PGSSLROOTCERT', 'PGCHANNELBINDING', 'PGGSSENCMODE'}
    if (not isinstance(owner, dict) or not required <= set(owner) or set(owner) - required - {'PGCONNECT_TIMEOUT'}
            or any(not isinstance(value, str) for value in owner.values())
            or not isinstance(expected_host, str) or not re.fullmatch(r'ep-[a-z0-9-]+(?:\.[a-z0-9-]+)+\.neon\.tech', expected_host)
            or expected_host.split('.')[0].endswith('-pooler') or owner['PGHOST'] != expected_host
            or owner['PGPORT'] != '5432' or owner['PGDATABASE'] != 'goldtech_synthetic'
            or owner['PGUSER'] != 'goldtech_synthetic_owner' or not owner['PGPASSWORD']
            or owner['PGSSLMODE'] != 'verify-full' or owner['PGSSLROOTCERT'] != 'system'
            or owner['PGCHANNELBINDING'] != 'require' or owner['PGGSSENCMODE'] != 'disable'
            or ('PGCONNECT_TIMEOUT' in owner and (not owner['PGCONNECT_TIMEOUT'].isdigit()
                                                   or not 1 <= int(owner['PGCONNECT_TIMEOUT']) <= 30))):
        raise ValueError('Backup connection does not match the approved owner and TLS policy')
    with _locations(archive, key) as (archive, archive_fd, key, key_fd):
        with _private_file_at(key_fd, key.name) as file:
            secret = _key_secret(file)
            try:
                os.stat(archive.name, dir_fd=archive_fd, follow_symlinks=False)
            except FileNotFoundError:
                pass
            else:
                raise ValueError('Backup archive already exists')
            _unchanged_directory(archive.parent, archive_fd)
            _unchanged_directory(key.parent, key_fd)
            database, roles = _capture_database(owner)
            return _seal_at(archive, archive_fd, key, key_fd, file, secret, database, roles, binding)


def _capture_database(owner):
    binaries = _postgres_tools()
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'}
    env.update(owner | {'PGCONNECT_TIMEOUT': owner.get('PGCONNECT_TIMEOUT', '20'), 'PGAPPNAME': 'goldtech-populated-backup'})
    for binary, path in binaries.items():
        version = collect_bounded([path, '--version'], env, 1024, 10).decode('ascii', errors='replace')
        if not version.startswith(binary + ' (PostgreSQL) 18.'):
            raise ValueError('PostgreSQL 18 client tools are required')
    identity = collect_bounded([binaries['psql'], '-XqAt', '-v', 'ON_ERROR_STOP=1', '-c',
        "SELECT concat_ws('|',current_user,current_database(),current_setting('server_version_num')::int / 10000,current_setting('transaction_read_only'))"],
        env, 1024, 30).decode('ascii', errors='replace').strip()
    if identity != 'goldtech_synthetic_owner|goldtech_synthetic|18|off':
        raise ValueError('Backup SQL identity does not match the approved target')
    database = collect_bounded([binaries['pg_dump'], '--format=custom', '--blobs', '--no-password'], env, LIMIT, 600)
    roles = collect_bounded([binaries['pg_dumpall'], '--roles-only', '--no-role-passwords', '--no-password',
                             '--database', 'goldtech_synthetic'], env, LIMIT, 600)
    return database, roles


@contextmanager
def _private_directory(path):
    path = Path(os.path.abspath(path))
    flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW | os.O_CLOEXEC
    fd = os.open('/', flags)
    ancestry = []
    try:
        for component in path.parts[1:]:
            child = os.open(component, flags, dir_fd=fd)
            os.close(fd); fd = child
            info = os.fstat(fd)
            mode = stat.S_IMODE(info.st_mode)
            if (info.st_uid not in (0, os.getuid()) or
                    (mode & 0o022 and not (info.st_uid == 0 and mode & stat.S_ISVTX))):
                raise ValueError('Backup directory has an untrusted ancestor')
            ancestry.append((info.st_dev, info.st_ino))
        info = os.fstat(fd)
        if info.st_uid != os.getuid() or stat.S_IMODE(info.st_mode) != 0o700:
            raise ValueError('Backup directories must be owner-only')
        yield fd, ancestry
    finally:
        os.close(fd)


@contextmanager
def _locations(archive, key):
    archive, key = Path(os.path.abspath(archive)), Path(os.path.abspath(key))
    with _private_directory(archive.parent) as (archive_fd, archive_ancestry):
        with _private_directory(key.parent) as (key_fd, key_ancestry):
            a, k = os.fstat(archive_fd), os.fstat(key_fd)
            if (a.st_dev, a.st_ino) in key_ancestry or (k.st_dev, k.st_ino) in archive_ancestry:
                raise ValueError('Recovery key must be outside the backup directory')
            yield archive, archive_fd, key, key_fd


@contextmanager
def _private_file_at(directory, name):
    fd = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK | os.O_CLOEXEC, dir_fd=directory)
    with os.fdopen(fd, 'rb') as file:
        info = os.fstat(file.fileno())
        if (not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid()
                or stat.S_IMODE(info.st_mode) != 0o600 or info.st_nlink != 1):
            raise ValueError('Expected an owner-only regular file')
        yield file


def _unchanged_directory(path, fd):
    current, held = os.stat(path, follow_symlinks=False), os.fstat(fd)
    if not stat.S_ISDIR(current.st_mode) or (current.st_dev, current.st_ino) != (held.st_dev, held.st_ino):
        raise ValueError('Backup directory changed during the operation')


@contextmanager
def open_private_input(path):
    path = Path(os.path.abspath(path))
    with _private_directory(path.parent) as (directory, _):
        with _private_file_at(directory, path.name) as file:
            yield file
        _unchanged_directory(path.parent, directory)


def _key_secret(file):
    secret = file.read(65)
    if not re.fullmatch(rb'[0-9a-f]{64}', secret):
        raise ValueError('Recovery key must be a 32-byte random hex value')
    return secret


def _check_key(file, directory, name, secret):
    held = os.fstat(file.fileno())
    current = os.stat(name, dir_fd=directory, follow_symlinks=False)
    if (not stat.S_ISREG(current.st_mode) or current.st_uid != os.getuid()
            or stat.S_IMODE(current.st_mode) != 0o600 or current.st_nlink != 1
            or (held.st_dev, held.st_ino) != (current.st_dev, current.st_ino)):
        raise ValueError('Recovery key changed during the operation')
    file.seek(0)
    if file.read(65) != secret:
        raise ValueError('Recovery key changed during the operation')


def _crypt(secret, data, decrypt=False):
    read_fd, write_fd = os.pipe2(os.O_CLOEXEC)
    env = {'PATH': '/usr/bin:/bin', 'LC_ALL': 'C'}
    try:
        os.write(write_fd, secret)
        os.close(write_fd); write_fd = -1
        with tempfile.TemporaryDirectory(prefix='goldtech-gpg-') as gnupg_dir:
            os.chmod(gnupg_dir, 0o700)
            command = ['/usr/bin/gpg', '--batch', '--no-options', '--no-tty', '--no-symkey-cache',
                       '--homedir', gnupg_dir, '--pinentry-mode', 'loopback',
                       '--passphrase-fd', str(read_fd), '--max-output', str(2 * LIMIT + 1024 * 1024)]
            command += ['--decrypt'] if decrypt else ['--symmetric', '--cipher-algo', 'AES256', '--compress-algo', 'none']
            try:
                result = subprocess.run(command, input=data, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                        pass_fds=(read_fd,), timeout=300, env=env)
            except (OSError, subprocess.TimeoutExpired):
                raise ValueError('Backup cryptography did not complete') from None
            finally:
                try:
                    subprocess.run(['/usr/bin/gpgconf', '--homedir', gnupg_dir, '--kill', 'gpg-agent'],
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10, env=env)
                except (OSError, subprocess.TimeoutExpired):
                    pass
    finally:
        os.close(read_fd)
        if write_fd != -1:
            os.close(write_fd)
    if result.returncode:
        raise ValueError('Backup cryptography failed')
    return result.stdout


def load_separate_recovery_key(archive, key):
    """Verify archive and key live in distinct mode-0700 non-overlapping directories and read key."""
    with _locations(archive, key) as (_, _, key_path, key_fd):
        with _private_file_at(key_fd, key_path.name) as file:
            return _key_secret(file)


def gpg_symmetric(secret, data, *, decrypt=False):
    """Run symmetric AES-256 GPG with ephemeral 0700 homedir, --no-symkey-cache, and --passphrase-fd."""
    if not isinstance(secret, (bytes, bytearray)) or not secret:
        raise ValueError('Invalid backup recovery secret')
    return _crypt(bytes(secret), data, decrypt=decrypt)


def seal(archive, key, database, roles, binding):
    with _locations(archive, key) as (archive, archive_fd, key, key_fd):
        with _private_file_at(key_fd, key.name) as file:
            secret = _key_secret(file)
            return _seal_at(archive, archive_fd, key, key_fd, file, secret, database, roles, binding)


def _seal_at(archive, archive_fd, key, key_fd, file, secret, database, roles, binding):
    _binding(binding)
    if (not isinstance(database, bytes) or not database.startswith(b'PGDMP') or len(database) > LIMIT
            or not isinstance(roles, bytes) or not roles or len(roles) > LIMIT):
        raise ValueError('Invalid or oversized database backup input')
    manifest = {'binding': binding, 'database_sha256': hashlib.sha256(database).hexdigest(),
                'roles_sha256': hashlib.sha256(roles).hexdigest()}
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode='w') as bundle:
        for name, data in (('manifest.json', canonical(manifest)), ('database.dump', database), ('roles.sql', roles)):
            item = tarfile.TarInfo(name); item.size = len(data); item.mode = 0o600
            bundle.addfile(item, io.BytesIO(data))
    _check_key(file, key_fd, key.name, secret)
    encrypted = _crypt(secret, buffer.getvalue())
    _check_key(file, key_fd, key.name, secret)
    _unchanged_directory(archive.parent, archive_fd)
    _unchanged_directory(key.parent, key_fd)
    fd = os.open(archive.name, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=archive_fd)
    try:
        with os.fdopen(fd, 'wb') as output:
            os.fchmod(output.fileno(), 0o600)
            output.write(encrypted); output.flush(); os.fsync(output.fileno())
        os.fsync(archive_fd)
    except BaseException:
        try:
            os.unlink(archive.name, dir_fd=archive_fd)
        except OSError:
            pass
        raise
    _check_key(file, key_fd, key.name, secret)
    _unchanged_directory(archive.parent, archive_fd)
    _unchanged_directory(key.parent, key_fd)
    return hashlib.sha256(encrypted).hexdigest()


def open_bundle(archive, key, binding):
    _binding(binding)
    with _locations(archive, key) as (archive, archive_fd, key, key_fd):
        with _private_file_at(archive_fd, archive.name) as file:
            encrypted = file.read(2 * LIMIT + 1024 * 1024)
            if file.read(1):
                raise ValueError('Backup archive is too large')
        with _private_file_at(key_fd, key.name) as file:
            secret = _key_secret(file)
            raw = _crypt(secret, encrypted, decrypt=True)
            _check_key(file, key_fd, key.name, secret)
        _unchanged_directory(archive.parent, archive_fd)
        _unchanged_directory(key.parent, key_fd)
    try:
        with tarfile.open(fileobj=io.BytesIO(raw), mode='r:') as bundle:
            contents = {}
            for item in bundle:
                if (item.name not in {'manifest.json', 'database.dump', 'roles.sql'} or item.name in contents
                        or not item.isfile() or item.size > (65536 if item.name == 'manifest.json' else LIMIT)):
                    raise ValueError('Invalid backup bundle contents')
                contents[item.name] = bundle.extractfile(item).read()
            if set(contents) != {'manifest.json', 'database.dump', 'roles.sql'}:
                raise ValueError('Invalid backup bundle contents')
        manifest = json.loads(contents['manifest.json'], object_pairs_hook=unique_fields)
    except (tarfile.TarError, json.JSONDecodeError, OSError):
        raise ValueError('Invalid backup bundle') from None
    database, roles = contents['database.dump'], contents['roles.sql']
    if (not isinstance(manifest, dict) or set(manifest) != {'binding', 'database_sha256', 'roles_sha256'}
            or manifest['binding'] != binding or not database.startswith(b'PGDMP') or not roles
            or manifest['database_sha256'] != hashlib.sha256(database).hexdigest()
            or manifest['roles_sha256'] != hashlib.sha256(roles).hexdigest()):
        raise ValueError('Backup contents do not match the approved release')
    return database, roles
