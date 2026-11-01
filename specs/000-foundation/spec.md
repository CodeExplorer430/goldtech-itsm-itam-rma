# SPEC-000 — Integrated Goldtech IT Service Foundation

**Status:** Development-team baseline, not client-approved. **Evidence:** Internship observations; sanitized review of historical company reference archives; explicit user scope/platform decisions; current public framework docs.

## Problem

Employee issues arrive through informal channels; available technical forms, work logs, asset and RMA inventories are fragmented or inconsistently used. Goldtech needs auditable, centralized records without replacing necessary paper approvals.

## Goals

Consistent ticket lifecycle, IT-controlled owned asset registration, field identification and maintenance, separate customer product RMA handling, printable records, human-reviewed AI documentation refinement across Web/WPF, secure authoritative backend.

## Actors

Employee requester; IT technician; IT asset administrator; product-service staff; IT supervisor; system admin. Roles are initially proposed and require validation with current organization.

## Platform responsibilities

See `docs/architecture/platform-ownership.md`; no three-platform CRUD duplication.

## Must-have behavior (proposed)

- FR-001: Employee web ticket with permission-scoped status/history.
- FR-002: Web technician manual entry for Viber/phone/walk-in.
- FR-003: WPF ticket assignment, diagnosis, worklog, resolution with audit.
- FR-004: IT-only asset registration and unique service tags with web label output.
- FR-005: Android QR scan and authorized field inspection note.
- FR-006: WPF repairs/component removal/installation preserving histories.
- FR-007: Web external product/RMA intake and return/release.
- FR-008: WPF external RMA technical assessment/disposition.
- FR-009: Printable reports with blank paper approval/signature fields.
- FR-010: WPF and web AI draft refinements, no automatic authoritative mutations.
- FR-011: Server-enforced RBAC/resource permissions, concurrency and audit.

## Non-goals

Complete ERP, HRIS, purchasing, electronic signatures, automated diagnosis/repair, remote network administration, NAS backup automation, direct Viber integration without approval, universal legacy migration, offline sync and iOS guarantee.

## Acceptance

See `docs/testing/acceptance-matrix.md` (AC-01 through AC-08). Every acceptance test must state actors, setup, steps, expected response, audit and security checks; currently not executed.

## Open questions

Current role/department permissions, ticket escalation/SLAs, authoritative service-tag convention, paperwork handoff, product RMA dispositions, approved pilot infrastructure, actual model hardware, retention and privacy policy, user count and deployment authorization.
