"""Read-only release preflight for the approved local operator lane."""
import argparse
import json
import os
import subprocess
import sys
import zipfile

from infra.cloud.migration_artifact import verify_disposable

from infra.cloud.release import GITHUB_ACTIONS_APP_ID, REPO, request, verify_main
from scripts.seed_neon_target import neon_get, resolve

BASE = 'https://api.github.com/repos/' + REPO
TARGET = 'proud-union-14853659/br-cold-surf-bi7vni8w/goldtech_synthetic'
RULESET = 26365779


def verify_protection(token):
    ruleset = request(f'{BASE}/rulesets/{RULESET}', token)
    if (ruleset.get('name') != 'main-quality-gates' or ruleset.get('target') != 'branch'
            or ruleset.get('enforcement') != 'active' or ruleset.get('bypass_actors') != []):
        raise ValueError('Expected an active main quality ruleset without bypass actors')
    rules = {
        rule['type']: rule.get('parameters', {})
        for rule in request(BASE + '/rules/branches/main', token)
        if rule.get('ruleset_id') == RULESET
    }
    checks = rules.get('required_status_checks', {})
    contexts = {(entry['context'], entry.get('integration_id'))
                for entry in checks.get('required_status_checks', [])}
    if (not {'pull_request', 'non_fast_forward', 'deletion'} <= rules.keys()
            or checks.get('strict_required_status_checks_policy') is not True
            or not {(name, GITHUB_ACTIONS_APP_ID) for name in ('repository', 'api', 'windows')} <= contexts):
        raise ValueError('Main lacks the required pull request and GitHub Actions protections')


def preflight(sha, token):
    verify_protection(token)
    verify_main(sha, token)
    resolve(TARGET, TARGET)
    project, branch, _ = TARGET.split('/')
    branch_info = neon_get(f'/projects/{project}/branches/{branch}')['branch']
    project_info = neon_get(f'/projects/{project}')['project']
    if (branch_info.get('id') != branch or branch_info.get('name') != 'goldtech-synthetic-staging'
            or branch_info.get('current_state') != 'ready' or branch_info.get('default') is not False
            or branch_info.get('expires_at') is not None
            or project_info.get('region_id') != 'aws-ap-southeast-1'):
        raise ValueError('Expected the ready durable Singapore staging branch')
    return {'source_sha': sha, 'target': TARGET, 'stage': 'read_only_preflight'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sha', required=True)
    parser.add_argument('--rehearsal-run', type=int, required=True,
                        help='Run ID from the Staging migration evidence workflow on current main. '
                             'Use its successful first attempt within 24 hours.')
    args = parser.parse_args()
    try:
        evidence = preflight(args.sha, os.environ['GH_TOKEN'])
        evidence['disposable_rehearsal'] = verify_disposable(args.rehearsal_run, args.sha)
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError, zipfile.BadZipFile, RuntimeError) as error:
        print(f'Operator preflight failed ({type(error).__name__}).', file=sys.stderr)
        return 1
    print(json.dumps(evidence, sort_keys=True))
    return 0


if __name__ == '__main__':
    sys.exit(main())
