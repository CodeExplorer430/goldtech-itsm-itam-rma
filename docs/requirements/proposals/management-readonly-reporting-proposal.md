# Proposal — Evaluation of Read-Only Management Reporting (`ManagementViewer`)

- **Status:** Separate evaluation proposal — **NOT implemented** in PR `#164` / `v1.3.0-staging`.
- **Beneficiary:** Goldtech International Distributors, Inc. (sole client).

---

## 1. Question Under Evaluation
Does Goldtech genuinely need a dedicated aggregate-only `ManagementViewer` role so the **Business Unit Head** or **Service Consultant** can review operational summary metrics without being granted `Supervisor` (which carries ticket/asset/RMA assignment and handover write authority)?

## 2. Current Implementation Assessment
- Today, `GET /api/v1/reports/operational-summary` returns role-scoped aggregates:
  - `Supervisor` receives `company / company / company` (tickets, assets, RMA).
  - `AssetAdmin` receives `personal / company / restricted`.
  - `ServiceStaff` receives `personal / restricted / company`.
  - `AccountAdmin` (by itself) receives `personal / restricted / restricted`.
- **Observed gap:** If the Business Unit Head holds `AccountAdmin` + `Requester` (or a Service Consultant holds `ServiceStaff` + `Requester`) and needs read-only visibility into company-wide ticket/asset/RMA aggregate counts, the only current option is granting `Supervisor` — which unnecessarily confers operational write powers (`POST /tickets/{id}/assign`, `POST /assets/{id}/technician-assignment`, `POST /product-service-cases/{id}/assign`).

## 3. Recommended Minimal Design (If Approved Later)
- Introduce a single narrow composable role `ManagementViewer` (not tied to any job title) with **read-only aggregate access ONLY**:
  - **Permitted:** `GET /api/v1/reports/operational-summary` returning company-wide aggregate counts (`company / company / company`) and printable/CSV aggregate summary export.
  - **Denied (`403`/`404`):** Zero write endpoints across tickets, assets, RMA, or accounts; zero access to private ticket descriptions, technical findings/diagnoses, security event logs, or individual user directories beyond own profile.
- **Recommendation for academic pilot:** Defer until Goldtech confirms whether the Business Unit Head or Service Consultant actually requires direct in-app cross-domain summary dashboards (versus existing printed/exported reports from the Technical Head). Never grant `Supervisor` merely as a reporting workaround.
