#!/usr/bin/env python3
"""Reject empty, failed, skipped or inconsistent TRX execution evidence."""
from __future__ import annotations

import argparse
import hashlib
import re
from pathlib import Path
import sys
import xml.etree.ElementTree as ET


def verify(path: Path, expected: int | None = None, inventory: list[str] | None = None, inventory_sha256: list[str] | None = None) -> int:
    root = ET.parse(path).getroot()
    # Test-platform TRX uses this namespace; reject unrelated XML as evidence.
    ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
    summary = root.find('t:ResultSummary', ns)
    counters = root.find('t:ResultSummary/t:Counters', ns)
    if summary is None or counters is None:
        raise ValueError('TRX ResultSummary/Counters missing')
    counts = {key: int(value) for key, value in counters.attrib.items()}
    for key in ('total', 'executed', 'passed', 'failed', 'notExecuted'):
        if key not in counts:
            raise ValueError(f'TRX counter missing: {key}')
    if any(value < 0 for value in counts.values()):
        raise ValueError('Negative TRX counter')
    executed = counts['executed']
    if executed <= 0:
        raise ValueError('No tests executed')
    if counts['total'] != executed or counts['passed'] != executed:
        raise ValueError('TRX must report total == executed == passed; skips are not allowed')
    allowed = {'total', 'executed', 'passed', 'completed'}
    if any(value != 0 for key, value in counts.items() if key not in allowed):
        raise ValueError('TRX reports failed, skipped or incomplete tests')
    if summary.attrib.get('outcome') != 'Completed':
        raise ValueError('TRX run did not complete successfully')
    results = root.findall('t:Results/t:UnitTestResult', ns)
    if len(results) != executed or any(result.attrib.get('outcome') != 'Passed' for result in results):
        raise ValueError('TRX individual test outcomes disagree with successful counters')
    if expected is not None and executed != expected:
        raise ValueError(f'Expected {expected} executed tests; found {executed}')
    if inventory is not None and sorted(r.attrib.get("testName", "") for r in results) != sorted(inventory):
        raise ValueError("Executed desktop scenario inventory differs from reviewed baseline")
    if inventory_sha256 is not None:
        actual = [hashlib.sha256(r.attrib.get('testName', '').encode()).hexdigest() for r in results]
        if any(not isinstance(x, str) or not re.fullmatch('[0-9a-f]{64}', x) for x in inventory_sha256) or len(set(inventory_sha256)) != len(inventory_sha256):
            raise ValueError('Invalid or duplicate expected scenario hashes')
        if len(set(actual)) != len(actual) or sorted(actual) != sorted(inventory_sha256):
            raise ValueError('Executed full scenario identities differ from reviewed hashes')
    return executed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('trx', type=Path)
    parser.add_argument('--expected', type=int, help='Require this exact number of executed tests')
    parser.add_argument('--inventory', type=Path)
    parser.add_argument('--inventory-key', choices=['desktop-unit', 'desktop-integration'], default='desktop-unit')
    args = parser.parse_args()
    if args.expected is not None and args.expected <= 0:
        parser.error('--expected must be positive')
    try:
        import json
        baseline = json.loads(args.inventory.read_text()) if args.inventory else {}
        hashes = baseline.get(args.inventory_key + '-sha256')
        names = baseline[args.inventory_key] if args.inventory and hashes is None else None
        executed = verify(args.trx, args.expected, names, hashes)
    except (OSError, ValueError, ET.ParseError) as error:
        print(f'FAIL TRX: {error}', file=sys.stderr)
        return 1
    print(f'PASS TRX: {executed} executed, {executed} passed, zero failed/skipped.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
