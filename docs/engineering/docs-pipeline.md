# Documentation export policy

Markdown in the repository is authoritative. For substantial documents provide a generated `.docx` counterpart as required by the project's source engineering guidelines. Use Pandoc if installed:

```bash
python3 scripts/export_docs.py --check
python3 scripts/export_docs.py
```

This command creates DOCX versions under `docs/exported/` only when Pandoc is available. Visually inspect rendered DOCX pages before sharing externally; do not assert exported DOCX is perfect based on conversion exit code alone. All diagrams remain editable Mermaid files under `docs/architecture`. Do not commit or publicly distribute client source documents.

The consolidated SRS is authoritative at
`docs/requirements/software-requirements-specification.md`. Generate its DOCX and
PDF reading copies with `python3 scripts/export_docs.py --srs` (Pandoc and
LibreOffice required). A private temporary LibreOffice profile isolates conversion
from any running office session. The PDF is rendered from the generated DOCX;
inspect its pages before sharing. `--check` checks source presence only.
