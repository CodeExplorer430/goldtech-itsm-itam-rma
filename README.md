# Goldtech ITSM, ITAM & RMA

> **Greenfield engineering bootstrap** — an IT 110 academic case study for **Goldtech International Distributors, Inc.** This repository is a **development foundation**, not an approved or production-deployed company system.

An integrated IT support, internal asset lifecycle, and external product service/RMA system with distinct platform responsibilities:

| Client | Responsibility | Stack |
|---|---|---|
| Web | Employee requests; IT-authorized asset administration; external product intake/return; administrative reporting | React / TypeScript / Vite / Tailwind CSS / shadcn/ui |
| Windows | Technician workbench: triage, repair, component records, RMA technical assessment, document drafting | .NET 10 / WPF / WPF UI / CommunityToolkit.Mvvm |
| Android | Field assignments, QR asset lookup, site inspection notes | Flutter / Dart / Material 3 |
| Shared backend | Auth, permissions, lifecycle transitions, audit, persistence, AI orchestration | ASP.NET Core 10 / PostgreSQL / EF Core 10 |
| AI | Human-reviewed writing assistance only; never automatically changes records | Backend-controlled adapter: local Ollama by default; hosted synthetic-only exception per ADR-0008 (implementation planned) |

## Read first

1. [`AGENTS.md`](AGENTS.md) — cross-agent operating contract.
2. [`docs/engineering/constitution.md`](docs/engineering/constitution.md) — architecture/security/non-goals.
3. [`docs/architecture/platform-ownership.md`](docs/architecture/platform-ownership.md) — who owns each workflow.
4. [`specs/000-foundation/spec.md`](specs/000-foundation/spec.md) — project baseline, subject to client validation.
5. [`docs/engineering/bootstrap-status.md`](docs/engineering/bootstrap-status.md) — exactly what is and is not implemented.
6. [`docs/engineering/getting-started.md`](docs/engineering/getting-started.md) — local setup and platform caveats.

## Bootstrapped, not claimed complete

- API: pilot local accounts, revocable sessions, resource-scoped tickets, lifecycle commands, ETags, retries and immutable audit. See [backend runbook](docs/operations/pilot-backend.md) and [published contract](docs/api/openapi-v1.json). Human auth/schema review and client integration remain pending.
- Web: React/TypeScript/Tailwind starter and a small API health check; shadcn configured but components not generated yet.
- Windows: minimal WPF window with WPF UI theme resources and MVVM view model; compile/test only on Windows.
- Mobile: Flutter Dart starter + test source; Android native project files must be generated with the Flutter SDK.
- Data: PostgreSQL 18 with explicit EF Core migrations and PostgreSQL-backed integration tests.
- AI: contract, security and acceptance requirements; no model integrated or downloaded.
- Specs, architecture decisions, agent instructions, review templates and reproducible checks.

**No real employee/customer data, IPs, internal configuration archives, licenses or credentials are included.** Never add them to the repository or AI prompts.

## Quick start

See [`docs/engineering/getting-started.md`](docs/engineering/getting-started.md). For static bootstrap checks:

```bash
python3 scripts/verify.py --scope bootstrap
```

Full build/verification requires SDKs, package downloads, generated Flutter Android host, and an appropriate Windows machine. Do not report a green build until those checks actually run.

## Spec-driven workflow

`constitution → feature spec → clarify → plan/ADR → tasks → implement → test → security review → human review → merge → evidence`

Start with a feature under `specs/` using the templates. Maintain requirement IDs, acceptance criteria and owner boundaries. See [`docs/engineering/sdd-workflow.md`](docs/engineering/sdd-workflow.md).

## Client relationship and licensing

Prepared as an academic case-study proposal. Senior staff expressed interest during internships; that is not formal approval for deployment. No company intellectual property or private references are distributed. Repository license/visibility must be authorized before publishing; **no open-source license is granted by this bootstrap**.
