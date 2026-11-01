"""Select event-tree coverage when available, otherwise explicit candidate coverage."""
import json
import os
from pathlib import Path
import subprocess
import sys

kind = sys.argv[1]
required = {
    'desktop': 'apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj',
    'web': 'apps/web/package-lock.json',
    'mobile': 'apps/mobile/pubspec.lock',
}[kind]
head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
present = Path(required).is_file()
candidate = json.loads(Path('infra/ci/candidates.json').read_text())['desktop' if kind == 'desktop' else 'web']
selected = head if present else candidate
label = 'event tree' if present else 'UNMERGED CANDIDATE; not merged-tree acceptance'
print(f'{kind}: {selected} ({label}); backend/event={head}')
with open(os.environ['GITHUB_OUTPUT'], 'a') as output:
    output.write(f'ref={selected}\n')
with open(os.environ['GITHUB_STEP_SUMMARY'], 'a') as summary:
    summary.write(f'### {kind}\nBackend/event `{head}`; client `{selected}`. **{label}**.\n')
