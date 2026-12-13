#!/usr/bin/env python3
"""Verify pinned client snapshots; successful commands must include executed tests."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys

def enforce_count(kind: str, count: int, names: list[str]) -> None:
    baseline = Path(__file__).resolve().parents[1] / 'infra/ci/test-inventory.json'
    expected = json.loads(baseline.read_text())[kind + '-count']
    if sorted(names) != sorted(json.loads(baseline.read_text())[kind]):
        raise RuntimeError(f'{kind} executed scenario inventory differs from reviewed baseline')
    if count != expected:
        raise RuntimeError(f'Expected {expected} {kind} tests; found {count}')


NODE_VERSION = "v26.11.1"
FLUTTER_VERSION = "3.47.5"


def command(args: list[str], cwd: Path, *, capture: bool = False) -> str:
    if shutil.which(args[0]) is None:
        raise RuntimeError(f"Missing executable: {args[0]}")
    print(f"RUN ({cwd}): {' '.join(args)}", flush=True)
    result = subprocess.run(args, cwd=cwd, text=True, stdout=subprocess.PIPE if capture else None, check=False)
    if result.returncode:
        raise RuntimeError(f"Command exited {result.returncode}: {args[0]}")
    return result.stdout or ""


def validate_web_report(report: dict) -> int:
    total = report.get("numTotalTests")
    if not isinstance(total, int) or isinstance(total, bool) or total <= 0:
        raise RuntimeError("Web report contains no executed tests")
    if report.get("success") is not True or report.get("numFailedTests") != 0:
        raise RuntimeError("Web report indicates failed tests")
    for field in ("numPendingTests", "numTodoTests", "numPendingTestSuites"):
        if report.get(field, 0) != 0:
            raise RuntimeError(f"Web report contains skipped/pending tests: {field}")
    assertions = [case for suite in report.get("testResults", []) for case in suite.get("assertionResults", [])]
    if len(assertions) != total or report.get("numPassedTests") != total:
        raise RuntimeError("Web report test counts do not match actual assertions")
    if any(case.get("status") != "passed" for case in assertions):
        raise RuntimeError("Web assertions contain failed, skipped, or unexecuted tests")
    return total


def validate_mobile_report(lines: str) -> int:
    events = []
    for line in lines.splitlines():
        if line.strip():
            event = json.loads(line)
            # Flutter also emits tool-protocol arrays announcing test VM processes.
            # These are infrastructure events, never evidence that a test executed.
            if isinstance(event, list) and event and all(
                isinstance(item, dict) and item.get("event") == "test.startedProcess"
                for item in event
            ):
                continue
            if not isinstance(event, dict):
                raise RuntimeError("Unexpected Flutter machine protocol event")
            events.append(event)
    done = [event for event in events if event.get("type") == "done"]
    if len(done) != 1 or done[0].get("success") is not True:
        raise RuntimeError("Flutter run did not report successful completion")
    starts = {event["test"]["id"]: event["test"] for event in events if event.get("type") == "testStart"}
    finished = []
    for event in events:
        if event.get("type") == "error":
            raise RuntimeError("Flutter run emitted a test error")
        if event.get("type") != "testDone":
            continue
        if event.get("result") != "success" or event.get("skipped") is not False:
            raise RuntimeError("Flutter run contains failed or skipped tests")
        test = starts.get(event.get("testID"))
        if test is None:
            raise RuntimeError("Flutter test completion has no corresponding test start")
        if test.get("metadata", {}).get("skip") is True:
            raise RuntimeError("Flutter run contains skipped tests")
        if not event.get("hidden", False) and not test.get("name", "").startswith("loading "):
            finished.append(event["testID"])
    if not finished or len(set(finished)) != len(finished):
        raise RuntimeError("Flutter run contains no executed tests or duplicate completions")
    return len(finished)


def web(root: Path, output: Path) -> None:
    cwd = root / "apps/web"
    if command(["node", "--version"], cwd, capture=True).strip() != NODE_VERSION:
        raise RuntimeError(f"Node must be exactly {NODE_VERSION}")
    if not (cwd / "package-lock.json").is_file():
        raise RuntimeError("Web package-lock.json is required")
    command(["npm", "ci", "--ignore-scripts", "--no-audit", "--no-fund"], cwd)
    command(["npm", "run", "check"], cwd)
    report = output / "web-tests.json"
    report.unlink(missing_ok=True)
    command(["npm", "test", "--", "--reporter=json", f"--outputFile={report}"], cwd)
    count = validate_web_report(json.loads(report.read_text(encoding="utf-8")))
    result = json.loads(report.read_text(encoding="utf-8"))
    names = [case['fullName'] for suite in result['testResults'] for case in suite['assertionResults']]
    enforce_count("web", count, names)
    print(f"PASS web: {count} executed tests; no failures or skips. Report: {report}")


def mobile(root: Path, output: Path) -> None:
    cwd = root / "apps/mobile"
    version = json.loads(command(["flutter", "--version", "--machine"], cwd, capture=True))
    if version.get("frameworkVersion") != FLUTTER_VERSION:
        raise RuntimeError(f"Flutter must be exactly {FLUTTER_VERSION}")
    lock = cwd / "pubspec.lock"
    if not lock.is_file():
        raise RuntimeError("Mobile pubspec.lock is required")
    before = hashlib.sha256(lock.read_bytes()).digest()
    command(["flutter", "pub", "get", "--enforce-lockfile"], cwd)
    if not lock.is_file() or hashlib.sha256(lock.read_bytes()).digest() != before:
        raise RuntimeError("Flutter dependency restore changed pubspec.lock")
    # A checked-out Git snapshot must also remain clean relative to its committed lock.
    git_root = command(["git", "rev-parse", "--show-toplevel"], root, capture=True).strip() if (root / ".git").exists() else None
    if git_root and Path(git_root).resolve() == root:
        command(["git", "diff", "--exit-code", "HEAD", "--", "apps/mobile/pubspec.lock"], root)
    command(["flutter", "analyze", "--fatal-infos", "--no-pub"], cwd)
    report = output / "mobile-tests.jsonl"
    print(f"RUN ({cwd}): flutter test --machine --no-pub", flush=True)
    with report.open("w", encoding="utf-8") as stream:
        result = subprocess.run(["flutter", "test", "--machine", "--no-pub"], cwd=cwd, text=True, stdout=stream, check=False)
    if result.returncode:
        raise RuntimeError(f"Flutter tests exited {result.returncode}; see {report}")
    if not lock.is_file() or hashlib.sha256(lock.read_bytes()).digest() != before:
        raise RuntimeError("Flutter validation changed pubspec.lock")
    count = validate_mobile_report(report.read_text(encoding="utf-8"))
    events = [json.loads(line) for line in report.read_text().splitlines() if line.strip()]
    events = [event for event in events if isinstance(event, dict)]
    starts = {event['test']['id']: event['test'] for event in events if event.get('type') == 'testStart'}
    names = [starts[event['testID']]['name'] for event in events if event.get('type') == 'testDone' and not event.get('hidden', False) and not starts[event['testID']]['name'].startswith('loading ')]
    enforce_count("mobile", count, names)
    print(f"PASS mobile: {count} executed tests; no failures or skips. Report: {report}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("client", choices=("web", "mobile"))
    parser.add_argument("--root", required=True, type=Path, help="Pinned repository snapshot root containing apps/")
    args = parser.parse_args()
    root = args.root.resolve()
    if not root.is_dir():
        parser.error("--root must be an existing repository snapshot directory")
    output = root / ".tmp/verification"
    try:
        output.mkdir(parents=True, exist_ok=True)
        {"web": web, "mobile": mobile}[args.client](root, output)
    except (RuntimeError, OSError, ValueError, KeyError, TypeError) as error:
        print(f"FAIL {args.client}: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
