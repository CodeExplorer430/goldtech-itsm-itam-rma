"""Deliberately restricted connection format for disposable integration services."""
def validate_test_database(connection: str) -> None:
    import re
    pairs = {}
    for fragment in connection.split(';'):
        if not fragment:
            continue
        key, separator, value = fragment.partition('=')
        key = key.strip().casefold()
        if not separator or key in pairs or key not in {'host', 'port', 'database', 'username', 'password', 'timeout'} or any(c in value for c in '\r\n\"\''):
            raise ValueError('Only unquoted, unique integration-service connection fields are accepted')
        pairs[key] = value
    if pairs.get('host') not in {'localhost', '127.0.0.1'} or not re.fullmatch(r'[A-Za-z0-9_]+_test', pairs.get('database', '')):
        raise ValueError('Explicit loopback host and disposable _test database required')
    if 'port' in pairs and not (pairs['port'].isdigit() and 1 <= int(pairs['port']) <= 65535):
        raise ValueError('Invalid integration port')


def main() -> int:
    import os
    import sys
    try:
        validate_test_database(os.environ.get('ConnectionStrings__Database', ''))
    except ValueError:
        # Do not print the connection or parser input: it can contain credentials.
        print('Disposable database preflight rejected the configured target.', file=sys.stderr)
        return 2
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
