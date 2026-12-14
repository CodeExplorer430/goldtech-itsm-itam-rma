# Lightweight Software License Register — Standalone Proposal

- **Status:** Proposed standalone future module — **NOT implemented** in PR `#164` / `v1.3.0-staging`. Requires separate scope, schema, and role approval before implementation.
- **Origin:** Firsthand observation that the Business Unit Head handles software licensing alongside account administration.
- **Beneficiary:** Goldtech International Distributors, Inc. (sole client; no enterprise SAM/ERP suite, no vendor API integration, no procurement or accounting).

---

## 1. Clean Separated Data Model (No Mixed Enums)

Earlier drafts combined seat metric, term, and acquisition type in one `LicenseType` enum. This refined proposal separates the three orthogonal dimensions cleanly:

| Field | Type / Values | Purpose |
|---|---|---|
| `Id` | `uuid` | Immutable server-allocated primary key |
| `SoftwareName` | `varchar(120)` | Product name (e.g., `"Microsoft 365 Business Basic"`, `"Adobe Acrobat Standard"`) |
| `Publisher` | `varchar(120)` | Software vendor / publisher |
| `EntitlementMetric` | `PerUser` \| `PerDevice` \| `SiteWide` \| `ConcurrentSeat` | **How seats are counted** (binds allocation target type: `UserId` vs `InternalAssetId`) |
| `LicenseTerm` | `Perpetual` \| `Subscription` \| `MaintenanceRenewal` | **Duration / renewal model** |
| `AcquisitionArrangement` | `Retail` \| `Volume` \| `Oem` \| `OpenSource` \| `VendorBundle` | **How the license was acquired** (informational only; not procurement) |
| `EntitlementQuantity` | `int` (`>= 1`, nullable only for `SiteWide`) | Authorized seat cap enforced transactionally |
| `PurchaseReference` | `varchar(120)` (nullable) | Non-secret internal PO/invoice reference number (never financial ledger data) |
| `ActivationStatus` | `Active` \| `ExpiringSoon` \| `Expired` \| `Retired` | Operational status — **strictly zero activation keys, license files, or vendor credentials** |
| `ExpiresAt` | `timestamptz` (nullable) | Renewal / expiry visibility date for `Subscription` / `MaintenanceRenewal` |
| `Version` | `bigint` | Optimistic concurrency token (`ETag` / `If-Match`) |
| `Notes` | `varchar(1000)` (nullable) | Non-secret operational notes (validated to warn/block key-like strings) |

### Allocation & Immutable History Tables
- **`SoftwareLicenseAllocations`:** (`Id`, `LicenseId`, `AssignedUserId?`, `AssignedAssetId?`, `AllocatedAt`, `RevokedAt?`, `AllocatedByUserId`, `RevokedByUserId?`)
  - **Concurrency-safe seat enforcement:** Allocation locks the parent `SoftwareLicenses` row (`SELECT ... FOR UPDATE`), counts active allocations (`RevokedAt IS NULL`), and rejects over-allocation (`409 seat_limit_reached`) atomically.
  - Enforces target type consistency (`PerUser` -> active non-expired `UserId`; `PerDevice` -> existing `InternalAssetId`) and unique active allocation per `(LicenseId, Target)` via partial unique index.
- **`SoftwareLicenseHistory` (append-only DB trigger):** Records every license registration, quantity change, allocation, revocation, and retirement with actor, target, timestamp, and non-secret reason.

---

## 2. Expiry Visibility & Offboarding Integration
- **Renewal visibility:** `GET /api/v1/software-licenses?expiringWithinDays=30` surfaces upcoming subscription/maintenance renewals without automated purchasing or vendor calls.
- **Offboarding responsibility counts:** When implemented, extend `GET /api/v1/accounts/{id}/responsibilities` with an additive `activeLicenseAllocations` count so an `AccountAdmin` / `LicenseAdmin` sees seats to reclaim when an employee or intern leaves (still never blocking urgent account disablement).

---

## 3. Roles, Security & Strict Exclusions
- **Role option:** Recommend a narrow composable `LicenseAdmin` role (or explicit delegation to `AccountAdmin` only if approved by owner) — never auto-granted to `Technician` or `Supervisor`. Read-only summary available to `AssetAdmin` / authorized reviewers.
- **Strict security prohibitions:**
  - **Never** store plaintext product keys, MAK/KMS secrets, vendor portal passwords, or subscription billing cards.
  - **Never** connect to Microsoft/Adobe/vendor administration APIs without separate authorization.
  - **Never** implement purchasing workflows, budget approvals, financial accounting, or automated legal compliance certification.
