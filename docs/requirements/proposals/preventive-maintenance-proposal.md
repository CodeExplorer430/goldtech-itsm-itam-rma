# Proposal — Minimal Preventive Maintenance Planning for Internal Assets

- **Status:** Separate future proposal — **NOT implemented** in PR `#164` / `v1.3.0-staging`.
- **Beneficiary:** Goldtech International Distributors, Inc. (sole client).
- **Domain Boundary:** Applies strictly to `InternalAsset` (Goldtech-owned internal equipment); never mixed with external `CustomerProduct` / RMA records.

---

## 1. Problem Statement
The current asset module records reactive repairs, component changes, and ad-hoc field inspections (`AssetInspections`), but provides no way to record an optional next preventive maintenance date or surface overdue internal equipment for routine physical servicing.

## 2. Proposed Minimal Scope
Add optional per-asset preventive maintenance fields without imposing universal schedules, automatic ticket storms, or enterprise SLA policies:
- Additive nullable fields on `InternalAsset`:
  - `MaintenanceIntervalDays` (`int?`, optional, e.g., 90 / 180 / 365, bounded `7..1095`)
  - `NextMaintenanceDueAt` (`DateTimeOffset?`, optional explicit due date)
  - `LastMaintenanceCompletedAt` (`DateTimeOffset?`, recorded when an authorized technician logs a preventive maintenance inspection/service entry)
- **Preservation of history:** Completing a preventive check appends an immutable `AssetInspection` or `AssetHistory` record (`action = "preventive_maintenance"`) rather than overwriting prior inspection or component history.
- **Read views:** Add a bounded filter `maintenanceDueBefore=<utc>` on `GET /api/v1/assets` so `AssetAdmin` and `Supervisor` can view upcoming/overdue internal assets and manually assign technicians or schedule routine work.

## 3. Roles & Non-Goals
- `AssetAdmin` and `Supervisor` configure optional `MaintenanceIntervalDays` / `NextMaintenanceDueAt`; assigned `Technician` records completed preventive checks via existing inspection/history workflows.
- **Explicit non-goals:** No mandatory company-wide maintenance calendar, no automatic ticket generation on cron schedules, no SLA breach scoring, no vendor warranty/procurement automation, and no changes to `CustomerProduct` RMA workflows.
