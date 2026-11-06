# Bootstrap verification and incomplete work

## Current backend change

The A–B backend branch adds pilot identity/session authorization, PostgreSQL models/migrations, tickets, immutable audit and a generated contract. See [backend runbook](../operations/pilot-backend.md) and [verification evidence](../testing/evidence-log.md). Client integration, production approval and human auth/schema review remain pending.

## Historical seed status

- **Present:** repository structure, project governance, specs/templates, ADRs, architecture diagrams, platform source skeletons, CI starter workflows, development Postgres Compose, verification script.
- **Not implemented:** auth/RBAC; EF Core models/migrations; tickets/assets/RMA business endpoints; QR scanning; service report generation; Ollama integration; working inter-client transactions; client pilot; deployment approval.
- **Not executed during ZIP generation:** .NET compilation (SDK unavailable), WPF Windows build/UI (Windows unavailable), Flutter analyze/test (SDK unavailable), Docker build/compose (Docker unavailable), JS dependency install/build (registry unavailable).
- **Executable validation:** Python structural check and any available static syntax checks; see `bootstrap-validation.json` in the ZIP root for actually recorded results.

## Next human release gates

1. Confirm authorized deployment and data handling with Goldtech; no production use before approval.
2. Generate committed npm and Flutter lockfiles, validate all SDK versions and packages.
3. Compile and run all platform skeletons, especially WPF on a real Windows host.
4. Complete spec/contract for authentication then first end-to-end ticket vertical slice.
5. Introduce role/resource-level access tests before exposing any records.
6. Validate model hardware, model license and AI drafting faithfulness tests before claiming AI ready.

No branch, PR, hosted GitHub repo, release, model installation or client approval is created by this archive.
