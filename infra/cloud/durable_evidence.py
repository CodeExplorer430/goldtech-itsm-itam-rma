"""Authenticate local release records with a key kept outside the release directory."""
from contextlib import contextmanager
import fcntl
import hashlib
import hmac
import json
import os
from pathlib import Path
import stat
import tempfile

from infra.cloud.migration_artifact import require_fields as require_bindings, unique_fields


def canonical(record):
    return json.dumps(record, allow_nan=False, sort_keys=True, separators=(',', ':')).encode()


def private_directory(path):
    path = Path(path).absolute()
    info = path.lstat()
    if not stat.S_ISDIR(info.st_mode) or stat.S_IMODE(info.st_mode) != 0o700 or info.st_uid != os.getuid():
        raise ValueError('Expected an operator-owned mode 0700 directory')
    return path


@contextmanager
def private_file(path):
    with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), 'rb') as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid() or stat.S_IMODE(info.st_mode) != 0o600:
            raise ValueError('Expected an operator-owned mode 0600 regular file')
        yield file


class Ledger:
    def __init__(self, directory, key):
        self.directory = private_directory(directory)
        if Path(key).resolve().is_relative_to(self.directory.resolve()):
            raise ValueError('Keep the release key outside the release directory')
        with private_file(key) as file:
            self.key = file.read(33)
        if len(self.key) != 32:
            raise ValueError('Expected a 32-byte local release key')

    def mac(self, name, record):
        return hmac.digest(self.key, b'goldtech-release-v1\0' + name.encode() + b'\0' + canonical(record), 'sha256').hex()

    def write(self, name, record):
        with tempfile.NamedTemporaryFile(dir=self.directory, delete=False) as temp:
            path = Path(temp.name)
            try:
                temp.write(canonical({'record': record, 'mac': self.mac(name, record)}))
                temp.flush()
                os.fsync(temp.fileno())
                os.replace(path, self.directory / (name + '.json'))
                fd = os.open(self.directory, os.O_DIRECTORY)
                try:
                    os.fsync(fd)
                finally:
                    os.close(fd)
            finally:
                path.unlink(missing_ok=True)

    def read(self, name):
        with private_file(self.directory / (name + '.json')) as file:
            data = file.read(65537)
        if len(data) > 65536:
            raise ValueError('Release record is too large')
        envelope = json.loads(data, object_pairs_hook=unique_fields)
        record, signature = envelope['record'], envelope['mac']
        if not isinstance(record, dict) or not isinstance(signature, str) or not hmac.compare_digest(
                signature, self.mac(name, record)):
            raise ValueError('Release record authentication failed')
        return record

    def verify_archive(self, name, expected):
        with private_file(self.directory / name) as file:
            digest = hashlib.file_digest(file, 'sha256').hexdigest()
        if digest != expected:
            raise ValueError('Release archive checksum does not match')

    @contextmanager
    def lock(self):
        with (self.directory.parent / '.goldtech-synthetic-release.lock').open('a') as file:
            fcntl.flock(file, fcntl.LOCK_EX | fcntl.LOCK_NB)
            yield
