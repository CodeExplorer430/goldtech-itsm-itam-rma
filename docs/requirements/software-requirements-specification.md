---
title: Goldtech Software Requirements Specification
subtitle: Synthetic academic pilot — integration baseline
date: 2026-11-06 (reconciled 2026-12-11)
lang: en
---

# Status and authority

This SRS consolidates the repository constitution (`docs/engineering/constitution.md`), platform ownership (`docs/architecture/platform-ownership.md`), ADRs 0001–0008, practical workflow alignment (`docs/requirements/practical-workflow-alignment.md`), and scoped feature specifications. Markdown is authoritative; DOCX and PDF are generated reading copies. This document does not establish verified Goldtech operational policy. Historical records and interface designs are evidence, not approval. Conflicts are resolved through reviewed ADR/spec changes, never by client behavior.

**Historical foundation approval record (2026-11-06 baseline, preserved verbatim):**

The user explicitly approved foundation PR #1 at e7d190eeae9be8f6985e88ab73af4b217eb4f541 for a synthetic academic pilot, including identity, authorization, schema and audit privilege limitations. The decision is recorded on PR #1 (comment 6675067208). It is the user's decision, not an agent-issued independent human review. Later module roles, schemas, AI acceptance and production deployment require separate decisions.

**Dated amendment and reconciliation record (2026-12-09 to 2026-12-11):**

- **2026-12-09 (ADR-0008):** The owner approved opt-in hosted synthetic-only inference for isolated academic staging (`Issue #43`, comment `7543726298`). That decision excludes real company records, production use, pre-approved models, unqualified activation, and paid usage.
- **2026-12-10 & 2026-12-11 (Practical workflow alignment):** Miguel's firsthand internship observations and owner-approved practical realignment (`WFA-01`..`WFA-08`) were documented in `docs/requirements/practical-workflow-alignment.md`, amending `ADR-0006`, `ADR-0007`, `SPEC-001`, and `SPEC-002`. Firsthand internship observations remain clearly distinguished from verified current Goldtech company policy.
- **2026-12-11 (Protected `main` reconciliation at `23e7772`):** Domain work packages WP-01 through WP-04 and backend practical workflow amendments (`WFA-01`..`WFA-08`) are implemented and merged on protected `main` (`23e7772`, 44-path `docs/api/openapi-v1.json`) with synthetic staging live on Render, Neon PostgreSQL, Cloudflare R2, and Netlify. Merged implementation status is distinct from open client validation, native Windows UI verification, and AI qualification acceptance gates.

# Purpose, practical workflow objective, and boundaries

Goldtech International Distributors, Inc. is the sole proposed client and beneficiary. Affiliated-company employees may receive authorized IT support within scope without expanding system ownership, asset ownership, tenant-isolation obligations, or group-wide deployment claims, and without publishing internal company lists or staffing counts.

The practical workflow objective is to formalize everyday computer servicing, troubleshooting, repairs, preventive maintenance, component replacement, field asset support, and external customer product service records for a small hands-on internal IT team without imposing enterprise ITIL/ITSM bureaucracy, SLA contracts, change-management boards, or separate job positions. Existing communication channels remain legitimate and first-class: direct verbal communication, walk-in, telephone, VoIP, Viber, and Web portal (`Web`, `Phone`, `VoIP`, `Viber`, `WalkIn`). Employees are not forced to re-enter verbal or phone requests, and no automated messaging or telephony bot integration is required.

The system is an API-first modular monolith: ASP.NET Core owns authentication, authorization, workflow transitions, concurrency, audit, and report source data; PostgreSQL owns persisted state. Clients never connect directly to PostgreSQL. Internal Goldtech-owned assets (`InternalAsset`) and external customer or retailer products (`CustomerProduct`, `ProductServiceCase`, `RmaRecord`) are strictly separate domains.

Platform ownership (`ADR-0002`, `docs/architecture/platform-ownership.md`) remains intact:

- **Web (React):** Employee request intake/status, technician/supervisor assisted manual intake (`/manual-intake`), IT-restricted internal asset registration and custody, external product/RMA intake and release/return, management views, and permitted ticket-text AI drafting.
- **Desktop (WPF):** Technician work queue, unassigned self-claim, diagnosis, work logs, pending-reason tracking, internal component repair history, external RMA technical assessment, technical service print output, AI work-log/report narrative drafting, and a toolbar `"Record request (Web)"` shortcut to Web `/manual-intake` (no duplicate WPF ticket-creation write surface).
- **Mobile (Flutter — Goldtech Field):** Assigned field tasks, asset QR scanning, scoped lookup, and inspection observations (online-only first release; no asset registration, custody transfer, RMA assessment, or autonomous approval).

**Explicitly excluded scope:** Paper signatures, purchasing approvals, external/management approvals, physical handover authorization, ERP/HRIS/POS/accounting, automated SLA enforcement, remote device control, bulk legacy migration, autonomous AI writes or diagnoses, and real/confidential Goldtech data processing in staging.

# Foundation and practical workflow requirements

## Identity, roles, and browser boundary

- **SEC-01:** Operator-provision local ASP.NET Core Identity accounts; expose no public registration or HTTP role-management endpoints, and never auto-create accounts from free-text manual intake. Lock failed-password attempts and rate-limit login with generic failures.
- **SEC-02:** Issue cryptographically random opaque native bearer sessions; persist token hashes, expire after eight non-sliding hours, and reject disabled, locked, or security-stamp-changed accounts. Read current roles server-side on every request. Logout revokes the session and records security history atomically.
- **SEC-03:** Browser authentication uses the `Secure`, `HttpOnly`, `SameSite=Strict`, `Path=/` `__Host-Goldtech` cookie. Cookie login requires an exact same-origin `Origin` header. Retrieve the JSON CSRF token from `GET /api/v1/auth/csrf` and send `X-CSRF-TOKEN` on cookie-authenticated mutations. Require HTTPS and reviewed same-origin proxy configuration.
- **SEC-04:** Never log passwords, tokens, private infrastructure, source narratives, or customer/employee records. Use synthetic fixtures, scoped read models, safe attachments, and bounded validated inputs. Production retention, backup/restore, and proxy topology remain deployment decisions.
- **WFA-03 (Composable roles, not job titles):** The pilot provisions five composable permission roles: `Requester`, `Technician`, `Supervisor`, `AssetAdmin`, and `ServiceStaff`. Roles enforce permissions rather than headcount or hierarchy: a hands-on IT Head may hold multiple roles (e.g., `Supervisor` + `Technician` [+ `AssetAdmin`]), while interns receive individually attributed, time-limited, least-privilege operator-provisioned accounts with immediate session revocation upon disablement. `AssetAdmin` and `ServiceStaff` grant no ticket privileges by themselves.

## Tickets, practical intake, and technical work

- **TKT-01:** Persist exact five canonical states (`Open`, `Assigned`, `InProgress`, `Resolved`, `Closed`) and five source channels (`Web`, `Phone`, `Viber`, `WalkIn`, `VoIP`). Compatibility labels `Submitted` and `EmployeePortal` map to `Open` and `Web` at client boundaries; do not invent a sixth status.
- **TKT-02 & WFA-01 / WFA-02 (Multi-channel intake and scoped directory lookup):** Requesters read and close/reopen their own tickets; Technicians read assigned tickets; Supervisors manage the queue and assignment. `Technician` and `Supervisor` manual intake requires an existing enabled requester and derives reporter identity from authentication without broadening read scope. `POST /api/v1/tickets` supports optional bounded intake metadata (`equipmentReference`, `location`, `department`) and returns a creation receipt. Bounded, read-only enabled-account directory lookups (`GET /api/v1/directory/requesters` for `Technician`/`Supervisor`; `GET /api/v1/directory/technicians` for `Supervisor` only) exclude disabled accounts and sensitive fields. First-time manual entry targets 30–60 seconds as a usability design goal (not an SLA), with explicit duplicate guidance and no silent merges or fabricated timestamps.
- **WFA-07 (Minimized unassigned queue and atomic self-claim):** `GET /api/v1/tickets/unassigned` (`Technician` and `Supervisor`) returns a bounded, minimized list of eligible `Open` unassigned tickets while withholding private `description`, `findings`, `verifiedDiagnosisId`, and technical history until claimed. `POST /api/v1/tickets/{id}/claim` (`Technician` only, `Open` unassigned tickets only, `If-Match` + `Idempotency-Key`) atomically transitions `Open -> Assigned` to the caller with single-winner concurrency and no takeover of already-assigned tickets. `Supervisor` retains full `assign` authority.
- **TKT-03 & WFA-04 (Honest diagnosis verification and resolution gate):** Assigned Technicians in `InProgress` save attributed findings (`POST /api/v1/tickets/{id}/findings`) and evidence-backed diagnosis revisions (`POST`/`GET /api/v1/tickets/{id}/diagnosis`). Diagnosis carries additive `CauseStatus` (`ConfirmedCause`, `CauseUnconfirmed`, `NotApplicable`) and `OutcomeStatus` (`VerifiedResolved`, `WorkaroundApplied`, `NotReproduced`, `Unresolved`) alongside mandatory current-cycle `Evidence`. Resolution (`POST /api/v1/tickets/{id}/resolve`) requires a saved current-cycle verified diagnosis with `OutcomeStatus != Unresolved` (`409 diagnosis_required` otherwise), letting technicians truthfully document routine fixes (such as a printer restart followed by a verified test page) without fabricating a root cause. New findings invalidate active verification; reopening increments `WorkCycle`, clears `VerifiedDiagnosisId`, and retains prior history. Neither clients nor AI may bypass or satisfy this gate.
- **WFA-08 (Optional pending reason and Supervisor handover):** Assigned Technicians in `InProgress` may record or clear optional `PendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded`) and `PendingNote` via `POST /api/v1/tickets/{id}/pending` (`If-Match` + `Idempotency-Key`) while canonical status stays `InProgress`. Pending metadata auto-clears on `resolve` and never confers in-app purchase or management approval authority. Supervisors may perform `InProgress -> Assigned` handover via `POST /api/v1/tickets/{id}/assign`, preserving audit attribution and requiring the receiving technician to start work explicitly.
- **TKT-04:** Require `Idempotency-Key` for commands and quoted numeric ETag `If-Match` for versioned updates. Commit state, history, and retry receipts atomically. Recheck current resource and operation authorization before returning cached replay results. Concurrent writers cannot silently overwrite state.
- **TKT-05:** Preserve original narratives, diagnosis revisions, and append-only audit history. Application guards and PostgreSQL triggers reject audit `UPDATE`/`DELETE`. Because table owners can bypass triggers, runtime credentials must be non-owner and separate from operator migration credentials.

## Contracts and failure semantics

`docs/api/openapi-v1.json` (44 paths at merged `main` `23e7772`) is the authoritative wire contract, paired with `docs/api/compatibility-matrix.md`. Clients consume UUIDs and bounded pagination. Failure semantics are consistent across modules: missing preconditions return `428`, stale versions (`412`), retry/state/diagnosis conflicts (`409`), invalid input (`400`), unauthenticated access (`401`), forbidden actions (`403`), and inaccessible resources (`404`). Return correlated `ProblemDetails` and stable error codes where defined by OpenAPI without inventing undocumented session distinctions.

# Implemented domain work packages (merged on protected `main`)

The work packages below were originally scoped as feature-branch proposals in the 2026-11-06 baseline and are now **implemented and merged on protected `main`** (`23e7772`), with synthetic staging deployed on Render, Neon PostgreSQL, Cloudflare R2, and Netlify. Merged implementation proves code and automated test integration; it does not replace client operational acceptance or open qualification gates.

| Package | Scope & specifications | Merged status (`main` `23e7772`) | Open acceptance gates |
|---|---|---|---|
| WP-01 | Internal asset registry, QR, technical history, report (`SPEC-006/007/008`) | Merged & staged (asset APIs) | Operational policy & role/schema sign-off |
| WP-02 | External customer product servicing & RMA (`SPEC-008/009`) | Merged & staged (RMA APIs) | Operational policy & paper-handover validation |
| WP-03 | Web, WPF Desktop, Flutter Field, Netlify Showcase (`SPEC-002`–`005`, `WFA-05/06`) | Merged & staged; practical client PRs in progress/verified | Native Windows UI unverified; live user tests |
| WP-04 | Human-reviewed AI documentation drafting (`SPEC-006/007/010`, `ADR-0008`) | Merged (`bounded-v5`, `3cc2626`); AI disabled in staging | 2 human reviewers, Issue #43 acceptance, Taglish review |

## WP-01: Internal asset registry, QR, technical history, and technical report

Covers `SPEC-006` (asset registry), `SPEC-007` (asset technical history), and `SPEC-008` (asset technical report). `AssetAdmin` registers internal company equipment and manages custody; `Supervisor` assigns technical work; `Requester` reads current custody; assigned `Technician` records observations and component changes.

The server allocates non-reused `GT-AST` sequence tags and random opaque QR tokens (sequence gaps are valid); caller-supplied tags, IDs, or QR tokens are rejected, and QR possession never grants access without authorization. Implemented endpoints (`/api/v1/assets`, `/api/v1/assets/{id}`, `/api/v1/assets/qr/{token}`, `/custody`, `/technician-assignment`, `/history`, `/inspections`, `/components`, `/component-changes`, `/technical-report`) follow the foundation ETag, idempotency, transactional rollback, and non-replaying authorization contract. Physical component UUIDs and actor/timestamp replacement logs are preserved; database constraints enforce one active installation per component globally and one active component per asset slot; descriptive serial numbers are not assumed globally unique. Inspections record field observations without silently altering authoritative condition or resolving tickets.

## WP-02: Customer product servicing and RMA

Covers `SPEC-008` (product service) and `SPEC-009` (RMA AI narrative composition). `CustomerProduct`, `ProductServiceCase`, and `RmaRecord` remain isolated from `InternalAsset`. `ServiceStaff` performs intake and release/return; `Supervisor` assigns technical work; assigned `Technician` conducts assessment.

Implemented `/api/v1/product-service-cases` workflows enforce `Received -> Assigned -> Assessing -> Assessed -> Released` across `/assign`, `/start`, `/assessment`, `/complete`, `/release`, `/history`, and `/report`, including the PR #27 replay-authorization regression fix. Completion requires a saved assessment, which becomes immutable once completed. Release records external approval and recipient references without granting approval authority; printed report signature fields remain blank for physical paper signing.

## WP-03: Cross-platform clients and public showcase

Covers the React Web portal (`apps/web`), WPF Desktop Technician Workbench (`apps/desktop`, `SPEC-002`–`005`), Flutter Goldtech Field Android app (`apps/mobile`), and Netlify Public Showcase (`apps/landing`). Clients consume the backend HTTPS API exclusively, preserve `ADR-0002` platform ownership (`WFA-05`), and avoid simulated AI or fabricated QR workarounds.

Public showcase copy (`WFA-06`) uses ordinary workplace language, clearly discloses fictional student-demo status, avoids company-adoption or enterprise-compliance claims, and omits restricted company lists, internal staffing counts, or subjective employment allegations. Client practical-workflow alignment PRs (Web upgraded `/manual-intake` and directory pickers; WPF unassigned queue/claim, pending reason, honest diagnosis fields, and `"Record request (Web)"` toolbar shortcut) are tracked in progress/verified against merged `23e7772`.

## WP-04: Human-reviewed AI documentation assistance

Covers `SPEC-006` (document drafts), `SPEC-007` (ordinary-save draft-origin provenance), `SPEC-010` (AI qualification), and `ADR-0008` (bounded semantic editing with opt-in hosted synthetic-only inference). `GET /api/v1/ai/capabilities` reports server-enforced availability, active edit policy, and qualification status; `POST /api/v1/ai/document-drafts` returns review-required suggestions or `needs_clarification` without writing domain records, diagnoses, statuses, or approvals; `GET /api/v1/tickets/{id}/draft-origins` exposes provenance saved through the ordinary authorized write path.

Local Ollama (`punctuation` policy) remains the default. Opt-in hosted synthetic-only Groq inference requires `Environment=Staging`, `Ai:Enabled=true`, `Ai:AllowExternalSynthetic=true`, `Ai:SyntheticDataOnly=true`, server-held `Ai__groq__ApiKey`, and per-request `externalProcessingConsent`. There is no automatic provider fallback, no client-side direct provider call, and manual operations remain unaffected during model outages (`502` malformed output, `503` unavailable, `504` timeout, `412` stale source).

The practical documentation policy `bounded-v5` (merged on `main` at `3cc2626`) frames editing in plain English, Filipino, and Taglish workplace language without ITIL/ITSM jargon while enforcing deterministic factual guards (`BoundedFidelity`, pinned by `AiQualificationBindingTests`) across three frozen synthetic corpora: `public60` (`tests/ai/qualification-corpus.json`), `heldout24` (`tests/ai/held-out-corpus.json`), and `practical36` (`tests/ai/practical-workflow-corpus.json`).

**Current AI qualification and staging status (honest gate record):** A live 120-case synthetic staging evaluation on `openai/gpt-oss-120b` under `bounded-v5` recorded `0` scalar violations (`50/60` public, `21/24` held-out, `29/36` practical, with `0` passthrough). Despite those automated results, `docs/ai/qualification-record.json` remains `status: "inactive"` and Render staging remains `Ai__Enabled=false` pending independent inspection by two distinct real human reviewers, Miguel's recorded owner acceptance comment on GitHub Issue #43, and Taglish stratum follow-up.

# Verification, traceability, and open gates

## Verification requirements

- **VER-01:** Execute locked restores, formatting checks, Release builds, dependency vulnerability audits, secret scans, OpenAPI snapshot checks, and real PostgreSQL integration tests. Bind every result to exact source SHA and command; a workflow definition is not execution evidence.
- **VER-02:** Run Windows Core unit tests and WPF compilation natively on Windows. Keep desktop HTTP/PostgreSQL integration on Linux unless Windows reliability is demonstrated. Automated smoke checks, Linux cross-target compilation, unit tests, integration tests, and interactive Windows UI acceptance are distinct claims.
- **VER-03:** Run React TypeScript/Vitest checks (web and landing) and Flutter analyzer/widget tests using verified pinned toolchains and committed lockfiles.
- **VER-04:** Apply additive migrations over synthetic seed data, verify retained history and model consistency, test non-owner PostgreSQL audit denial, and exercise disposable backup/restore before any operational promotion. Destructive `Down` migrations are not recovery plans.
- **VER-05:** Require protected branch checks, reviewed sensitive changes (auth, schema, contracts, AI policy), exact-head evidence, and post-merge `main` verification.

## Traceability and open acceptance gates

- **Traceability:** Foundation `SEC`/`TKT` requirements trace to `ADR-0006`, `ADR-0007`, and PR #1 test suites (`TicketTests`, `RetryAndSessionTests`, `DiagnosisTests`, `MigrationTests`). Practical workflow requirements `WFA-01`..`WFA-08` trace to `docs/requirements/practical-workflow-alignment.md`, amended `ADR-0006`/`ADR-0007`, `SPEC-001`, `SPEC-002`, `docs/api/openapi-v1.json` (44 paths at `23e7772`), and backend integration tests. WP-01 through WP-04 trace to `SPEC-006`–`SPEC-010`, `ADR-0008`, and their merged test suites.
- **Open client, platform, and qualification gates:**
  1. **Native Windows 11 interactive UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED`):** WPF compilation and unit tests do not substitute for interactive Windows 11 desktop verification.
  2. **AI qualification activation:** Two distinct real human reviewers, Miguel's Issue #43 acceptance comment, and Taglish stratum follow-up are required before activating `docs/ai/qualification-record.json` or setting `Ai__Enabled=true` in staging.
  3. **Client operational validation and unresolved backlog:** Current Goldtech operational confirmation is still required for priority levels, ticket taxonomy, retention periods, module role/schema policies, and end-to-end Web/Desktop/Android user acceptance. Candidate backlog items (Issue #5: allowed actions, display names, ticket/asset links, work-log reads, stable session error codes) require scoped contracts where not yet specified.
  4. **Production boundary:** No production deployment, third-party real-data AI processing, or confidential Goldtech operational data ingestion is authorized by this specification.
