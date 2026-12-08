---
title: Goldtech Software Requirements Specification
subtitle: Synthetic academic pilot — integration baseline
date: 2026-11-06
lang: en
---

# Status and authority

This SRS consolidates the repository constitution, platform ownership, ADRs 0001–0007 and scoped feature specifications. Markdown is authoritative; DOCX and PDF are generated reading copies. This document does not establish verified Goldtech operational policy. Historical records and interface designs are evidence, not approval. Conflicts are resolved through reviewed ADR/spec changes, never by client behavior.

The user explicitly approved foundation PR #1 at e7d190eeae9be8f6985e88ab73af4b217eb4f541 for a synthetic academic pilot, including identity, authorization, schema and audit privilege limitations. The decision is recorded on PR #1 (comment 6675067208). It is the user's decision, not an agent-issued independent human review. Later module roles, schemas, AI acceptance and production deployment require separate decisions.

# Purpose and boundaries

Goldtech International Distributors, Inc. is the proposed beneficiary. The system is an API-first modular monolith: ASP.NET Core owns policy and PostgreSQL owns persisted state. Clients never connect to the database. Internal company assets and external customer/retailer products are separate domains.

Web owns request intake, asset administration and external-product intake/return. WPF owns technician diagnosis, work logs, component work and technical assessment. Flutter owns assigned field scanning and observations. Paper signatures, purchasing, physical handover and external approvals stay outside the application. No bulk legacy import, ERP, accounting, remote control or autonomous AI operations are included.

# Foundation requirements

## Identity and browser boundary

- SEC-01: Operator-provision local ASP.NET Identity accounts; expose no public registration or role management. Foundation roles are Requester, Technician and Supervisor. Lock failed-password attempts and rate-limit login with generic failures.
- SEC-02: Issue cryptographically random opaque native sessions; persist token hashes, expire after eight non-sliding hours and reject disabled, locked or security-stamp-changed accounts. Read current roles for each authenticated request. Logout revokes the session and records security history atomically.
- SEC-03: Browser authentication uses the Secure, HttpOnly, SameSite=Strict, Path=/ __Host-Goldtech cookie. Cookie login requires exact same-origin Origin. Retrieve the JSON CSRF token from GET /api/v1/auth/csrf and send X-CSRF-TOKEN on cookie-authenticated mutations. Require HTTPS and reviewed same-origin proxy configuration.
- SEC-04: Never log passwords, tokens, private infrastructure, source narratives or customer/employee records. Use synthetic fixtures, scoped read models, safe attachments and bounded validated inputs. Production retention, backup/restore and proxy topology remain deployment decisions.

## Tickets and technical work

- TKT-01: Persist canonical states Open, Assigned, InProgress, Resolved and Closed; channels Web, Phone, Viber, WalkIn and VoIP. Compatibility labels Submitted and EmployeePortal map to Open and Web in clients.
- TKT-02: Requesters read their own tickets; Technicians read assigned tickets; Supervisors manage the queue and assignment. Technician/Supervisor manual intake requires an enabled requester and derives reporter identity from authentication. Intake does not grant unassigned queue access.
- TKT-03: Assigned Technicians save attributed findings and evidence-backed diagnosis revisions. Resolution requires saved verification for the current work cycle. New findings invalidate active verification; reopening increments the cycle and preserves history without carrying old verification forward.
- TKT-04: Require Idempotency-Key for commands and If-Match for versioned updates. Commit state, history and retry receipts atomically. Recheck current resource access before returning cached results. Concurrent writers cannot silently overwrite state.
- TKT-05: Preserve original narratives, diagnosis revisions and audit history. Application guards and PostgreSQL triggers reject audit UPDATE/DELETE. Owners can bypass these controls; runtime credentials must be non-owner and separate from migration credentials.

## Contracts and failures

The merged foundation's docs/api/openapi-v1.json is the wire contract, supported by its compatibility matrix. Clients consume UUIDs and bounded pagination. Missing preconditions return 428, stale versions412, retry/state/diagnosis conflicts 409, invalid input 400, unauthenticated access 401, forbidden actions 403 and inaccessible resources 404. Use correlated ProblemDetails and stable code where defined by OpenAPI; do not invent expired/revoked distinctions absent from the contract.

# Next domain work packages

These packages exist on feature branches and are proposed development policies, not merged authority. Preserve small reviewable PRs and review their actual current heads before integration.

## WP-01: Internal asset registry

Candidate PR #17; specification SPEC-006 asset registry. AssetAdmin registers equipment and custody; Supervisor assigns technical work; Requester reads current custody and Technician reads assigned assets. These new role policies require explicit human review.

The server allocates non-reused GT-AST sequence tags and random opaque QR tokens; gaps are valid. Reject caller-issued tag/id/QR values. QR possession never grants access. Proposed /api/v1/assets registration, scoped detail/list/QR/history, custody and technician-assignment commands use the foundation transaction, retry and version contract. Add assets, a sequence, unique QR identifiers, custody/assignment history and audit in an additive migration preserving ticket data.

Acceptance: unique server identities, rejected caller tags, denied unrelated QR/history access, revoked visibility after custody transfer, enabled-user checks, single-winner concurrency, atomic retries and rollback. Inaccessible resources 404, stale 412, missing 428 and retry conflicts 409.

## WP-02: Inspections and component history

Candidate PR #22, dependent on registry; SPEC-007 asset technical history. Only the assigned Technician appends observations and component changes. Inspections record observations without silently changing authoritative condition or diagnosing/resolving tickets.

Proposed asset inspections, components and component-changes endpoints preserve physical component UUIDs and installation/removal actors and times. Descriptive serial numbers are not assumed globally unique. Database constraints allow one active installation per component and one active component per asset slot. Add observations, installations and immutable change records without rewriting prior history.

Acceptance: scoped reads/writes, one active component globally under concurrency, complete replacement history, same-key single execution, and rollback of removal/audit when installation fails. Recheck current operation authorization before replay; reuse foundation failure semantics.

## WP-03: External product service and RMA

Candidate PR #18 plus replay-authorization fix #27; SPEC-008 product service. CustomerProduct, ProductServiceCase and RmaRecord remain separate from InternalAsset. Proposed ServiceStaff intake/release, Supervisor assignment and assigned-Technician assessment require separate human authorization/schema approval.

Proposed /api/v1/product-service-cases commands use Received → Assigned → Assessing → Assessed → Released. Completion requires a saved assessment. Release records external approval/recipient references; it does not grant approval. Report signature fields remain blank. Add separate product/service/history storage and server-issued references, preserving existing asset/ticket data.

Acceptance: denied unassigned assessment/release, saved-assessment gate, immutable completed assessment, external-reference validation, retry operation-role revalidation, stale-write rejection and atomic audit. Include the PR #27 regression before integration; earlier green tests do not waive that defect.

## WP-04: Local documentation drafting

Candidate PR #20 with provenance #23 and separately reviewed composition #25. Backend-only Ollama inference supports ticket/work-log/report narratives. No model is qualified by this SRS. Record context is authorized before invocation and minimized; no client accesses Ollama directly.

Proposed POST /api/v1/ai/document-drafts returns an explicitly review-required suggestion or needs_clarification. Generation never writes domain records, diagnoses, status or approvals. The ordinary authorized save path remains the persistence boundary. Preserve original text and source version. Context/provenance additions require separate additive migration review; the draft request alone needs no domain write.

Acceptance: unauthorized context never reaches the adapter, stale source 412, malformed output 502, unavailable model 503 and timeout 504. Manual work remains usable during model outage. Reject unsafe factual changes; do not replace refusal with simulated success. Test bilingual narratives, identifiers, quantities, negation and uncertainty. Adapter URL is operator-controlled with bounded requests and no redirects/tools.

# Verification and integration

- VER-01: Execute locked restores, formatting, Release builds, dependency vulnerability audit, secret scan, OpenAPI snapshot and real PostgreSQL integration tests. Bind every result to source SHA and command; a workflow definition is not execution evidence.
- VER-02: Run Windows Core unit tests and WPF compilation natively. Keep desktop HTTP/PostgreSQL integration on Linux unless Windows reliability is demonstrated. Automated smoke, compilation, unit tests, integration tests and interactive acceptance are separate claims.
- VER-03: Run React TypeScript checks/Vitest and Flutter analyzer/widget tests using verified pinned toolchains and committed locks. Missing projects/locks fail ordinary gates; frozen composites never substitute for the actual event tree.
- VER-04: Apply additive migrations to legacy synthetic records, verify retained values/history and model consistency, restore a disposable backup and test non-owner audit denial before staging use. Destructive Down migrations are not recovery plans.
- VER-05: Require protected checks, reviewed sensitive changes, exact-head evidence and resulting-main verification. Notify client owners with merge SHA and contract hash. Never bypass protection or merge accumulated unreviewed module compositions.

# Traceability and unresolved requirements

Foundation SEC/TKT requirements trace to ADR0006/0007 and TicketTests, RetryAndSessionTests, DiagnosisTests and MigrationTests in PR #1. WP-01–04 trace to their separate specs and regression suites; their green candidate evidence does not constitute operational acceptance.

Issue #5 is a candidate backlog: allowed actions, server-side filters, display names, ticket/asset links, work-log reads and stable session failure codes need scoped contracts and tests before clients depend on them. Priority, ticket type, SLA, assignment groups and retention need authorized operational confirmation. UI designs cannot establish these policies.

Outstanding gates include module role/schema approvals, current client simulated-AI/fabricated-QR defects, actual-main client integration, interactive Windows/browser/Android acceptance, usable model qualification, deployment proxy trust, least-privilege credentials and restore evidence. No production deployment or confidential-data processing is authorized.
