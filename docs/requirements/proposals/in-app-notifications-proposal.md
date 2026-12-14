# Proposal — Lightweight In-App Workflow Notifications

- **Status:** Separate future proposal — **NOT implemented** in PR `#164` / `v1.3.0-staging`.
- **Beneficiary:** Goldtech International Distributors, Inc. (sole client).
- **Dependencies:** None — strictly internal PostgreSQL + ASP.NET Core API with bounded client polling; **no** external messaging bots (Viber/SMS/Slack), email gateways, push services, or paid infrastructure.

---

## 1. Problem Statement
Technicians, Supervisors, Requesters, and Service Staff currently discover newly assigned tickets, status transitions, pending reasons, and completed repairs only by manually refreshing queues or detail views.

## 2. Proposed Minimal Scope
Derive notifications strictly from existing authoritative server-side workflow events inside the same database transaction that commits the domain transition:

| Event Source | Default Recipients (Resource-Scoped) |
|---|---|
| Ticket assigned / handed over (`POST /tickets/{id}/assign`) | Newly assigned `Technician` (and previous `Technician` on handover) |
| Ticket self-claimed (`POST /tickets/{id}/claim`) | Ticket `Requester` (status moved to `Assigned`) |
| Ticket pending reason updated (`POST /tickets/{id}/pending`) | Ticket `Requester` (non-technical summary only) and `Supervisor` queue visibility |
| Ticket resolved / reopened (`POST /tickets/{id}/{resolve,reopen}`) | Ticket `Requester` (on resolve) / assigned `Technician` (on reopen) |
| RMA assigned / handed over / assessment completed (`POST /product-service-cases/{id}/{assign,complete}`) | Assigned `Technician` / `ServiceStaff` (for release readiness) |

## 3. Data Model & API Shape (Proposed)
- Additive table `Notifications` (`Id`, `RecipientUserId`, `EntityKind`, `EntityId`, `EventType`, `Summary`, `CreatedAt`, `ReadAt`).
- Endpoints:
  - `GET /api/v1/notifications?unreadOnly=true&limit=25&cursor=...` (returns only rows where `RecipientUserId == currentUserId`, plus `unreadCount`).
  - `POST /api/v1/notifications/{id}/read` and `POST /api/v1/notifications/read-all`.
- Client refresh: bounded polling while tab/window is visible (e.g., 60s interval, paused when hidden/unauthenticated, respecting Render Free idle-to-zero behavior).
- Retention: bounded batch purge of read/aged notifications (e.g., 30 days) inside `ExpiredRecordCleanupRunner`.

## 4. Security, Privacy & Non-Goals
- **Privacy:** Requester notifications never include private technical findings, diagnoses, or work-log contents; disabled/expired recipients receive no new notifications.
- **No external channels:** No automated Viber/SMS/email sending, no WebSocket/SignalR scaling dependency, and no SLA escalation timers.
