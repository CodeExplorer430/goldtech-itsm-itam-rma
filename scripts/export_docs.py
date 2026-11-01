#!/usr/bin/env python3
"""Generate DOCX counterparts from Markdown with Pandoc; inspect resulting pages manually."""
from pathlib import Path
import argparse
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
FILES = [
    ROOT / 'docs/engineering/constitution.md',
    ROOT / 'docs/architecture/platform-ownership.md',
    ROOT / 'docs/ai/ai-documentation-assistant.md',
    ROOT / 'specs/000-foundation/spec.md',
]

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--check', action='store_true')
    opts = parser.parse_args()
    if opts.check:
        for source in FILES:
            if not source.is_file():
                raise SystemExit(f'Missing source: {source}')
        print('PASS docs sources present; Pandoc conversion not executed')
    else:
        if shutil.which('pandoc') is None:
            raise SystemExit('Pandoc is required to regenerate DOCX; see docs/engineering/docs-pipeline.md')
        out = ROOT / 'docs/exported'
        out.mkdir(parents=True, exist_ok=True)
        for source in FILES:
            target = out / (source.parent.name + '-' + source.stem + '.docx')
            subprocess.run(['pandoc', str(source), '-o', str(target)], check=True)
            # Layout normalization while keeping Pandoc's table-aware reference style.
            from docx import Document
            from docx.shared import Inches, Pt
            document = Document(target)
            for section in document.sections:
                section.top_margin = Inches(0.65)
                section.bottom_margin = Inches(0.65)
                section.left_margin = Inches(0.68)
                section.right_margin = Inches(0.68)
            document.styles['Normal'].font.size = Pt(9)
            for table in document.tables:
                for row in table.rows:
                    for cell in row.cells:
                        for paragraph in cell.paragraphs:
                            for run in paragraph.runs:
                                run.font.size = Pt(8)
            document.save(target)
            print(f'Generated {target.relative_to(ROOT)} — render and visually inspect before delivery')
