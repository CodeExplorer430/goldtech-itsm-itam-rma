# Platform responsibility matrix — v1.0 proposed baseline

**Web (React):** employee ticket submission/status; technician-assisted Viber/phone/walk-in intake; **IT-restricted** authoritative asset and service-tag registration, custody; external product/RMA intake, release/return; management dashboards; permitted AI draft request for ticket text.

**Desktop (WPF):** technicians' work queue/assignment, diagnosis, work logs, internal component/repair completion, external RMA technical assessment, printed technical service output and AI-assisted work-log/report narrative drafting.

**Android (Flutter):** assigned field tasks, asset QR scanning, lookup, inspection/maintenance observations. No asset registration, custody transfer, RMA assessment, autonomous approval or AI writing pilot requirement on mobile.

**Backend:** identity, record/resource authorization, server-defined transitions, concurrency, transactional write models, audits, document generation data, AI prompt minimization and draft validation. All clients call HTTPS API only.

| Operation | Web | WPF | Flutter |
|---|---|---|---|
| Submit employee request | **Write** | — | — |
| Log manual Viber/phone request | **Write (IT)** | — | — |
| Technician triage/diagnose/resolve | Read status | **Write** | Assigned note only |
| Issue asset/service tag | **Write (IT)** | Read | Read via QR |
| Custody assignment/transfer | **Write (IT)** | Read | Read |
| Repair component history | Read | **Write** | Inspection evidence |
| Register external product/RMA | **Write** | Read | — |
| RMA technical findings/disposition | Read | **Write** | — |
| Return/release record | **Write** | Read | — |
| Refine ticket description | **Review/write after acceptance** | — | — |
| Refine work logs/report narrative | — | **Review/write after acceptance** | — |
| PDF reports | Admin printing | Technical printing | — |

Roles, entity ownership, and client UX are separate: merely hiding a UI control is not authorization. Changes to this matrix require an ADR and spec update.
