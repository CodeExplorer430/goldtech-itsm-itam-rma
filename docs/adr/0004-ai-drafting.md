# ADR-0004 — Local AI only assists documentation

**Status:** Adopted for mandatory pilot. **Date:** 2026-11-01.

Use an isolated Ollama-backed service through the API for text suggestions on employee ticket descriptions and technician work logs/report narratives. Always show before/after, editable candidate and explicit accept/discard. Preserve originals, factual identifiers and uncertainty; do not let model write DB or invoke tools. RAG chatbot deferred. Alternative troubleshooting AI rejected for lower alignment with fragmented recordkeeping, added verification burden and outdated document risks. Minimum pilot: ticket refine + work-log refine + narrative draft, with failure/security tests.
