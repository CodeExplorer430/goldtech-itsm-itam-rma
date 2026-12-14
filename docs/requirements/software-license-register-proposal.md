# Proposal: Lightweight Software License Register (Deferred — Separate Approval Required)

- **Status:** Proposal only — **not implemented** in Issue `#163`. Requires separate requirements review, ADR/schema approval, and confidentiality sign-off before any code or migration work.
- **Business Context:** Firsthand operational observations indicate the Business Unit Head handles software-licensing responsibilities alongside account management for Goldtech International Distributors, Inc. This proposal scopes a minimal, practical register without ERP/procurement bloat or secret-storage risk.

## 1. Proposed Scope (In-Scope vs Explicitly Out-of-Scope)

| In-Scope (Lightweight Register) | Explicitly Out-of-Scope |
|---|---|
| Catalog of company software license entitlements (counts, renewals, non-secret references) | Storing plaintext product/activation keys, serial keys, or third-party vendor portal passwords |
| Allocation of seats to existing internal `User` accounts or `InternalAsset` hardware records | Vendor administration API integrations (Microsoft 365, Adobe, Google, etc.) |
| Append-only seat assignment and renewal audit history | Software procurement, purchase orders, invoicing, payment settlement, or accounting |
| Expiring-soon visibility and printable summary for external renewal review | Automated software discovery agents, license-enforcement blocking, or formal compliance certification |

## 2. Proposed Minimal Data Model

### `SoftwareLicenses` (entitlement header)
- `Id` (`Guid`)
- `SoftwareName` (`string`, max 120, required)
- `Publisher` (`string`, max 120, required)
- `LicenseType` (`PerUser` | `PerDevice` | `Subscription` | `Perpetual` | `Volume`)
- `EntitlementQuantity` (`int`, >= 1)
- `PurchaseReference` (`string?`, max 120 — external PO/invoice reference number only; no financial workflow)
- `ActivationStatus` (`Active` | `PendingRenewal` | `Expired` | `Retired` — status enum only, **zero activation keys**)
- `ExpiresAt` (`DateTimeOffset?` — null for perpetual)
- `Notes` (`string?`, max 1000 — explicitly validated/documented as non-secret operational notes)
- `Version` (`long`, concurrency token), `CreatedAt`, `CreatedBy`

### `SoftwareLicenseAssignments` (seat allocation)
- `Id` (`Guid`), `LicenseId` (`Guid`, FK `Restrict`)
- `AssignedUserId` (`Guid?`, FK `AspNetUsers` `Restrict`) and/or `AssignedAssetId` (`Guid?`, FK `InternalAssets` `Restrict`) — at least one required, matching `LicenseType`
- `AssignedAt`, `AssignedBy`, `RevokedAt`, `RevokedBy`, `RevokeReason` (max 300)

### `SoftwareLicenseEvents` (append-only audit)
- `Id` (`long`), `LicenseId` (`Guid`), `ActorId` (`Guid`), `Action` (`created` | `updated` | `seat_assigned` | `seat_revoked` | `retired`), `Detail` (max 300, non-secret), `At` (`DateTimeOffset`). Protected by PostgreSQL append-only triggers and EF `SaveChangesAsync`.

## 3. Role & Authorization Recommendation
- **Recommended option:** Reuse a narrowly scoped composable **`LicenseAdmin`** permission role (separate from `AccountAdmin` and `AssetAdmin`, composable so the Business Unit Head may hold `AccountAdmin` + `LicenseAdmin`, and `AssetAdmin` stays strictly internal hardware).
- **Alternative if minimizing roles:** Permit `AssetAdmin` only if Goldtech explicitly confirms hardware and software licensing share the same operational custodian.
- **Read-only visibility:** `Supervisor` may optionally receive read-only summary counts (not notes or purchase references) if approved; ordinary `Requester`, `Technician`, and `ServiceStaff` receive `403`.

## 4. Security, Privacy & Offboarding Integration
- **Zero secrets invariant:** UI, API validation, and operational policy explicitly prohibit entering product keys, activation codes, or vendor passwords in `Notes` or `PurchaseReference`.
- **Offboarding hook:** When an employee account is disabled (`ACC-10`), the offboarding responsibilities summary can later add an `assignedSoftwareSeats` count so the license administrator reclaims seats without auto-revoking vendor portals.
- **Database least privilege:** `goldtech_runtime` would receive `SELECT, INSERT, UPDATE` on `SoftwareLicenses` / `SoftwareLicenseAssignments` and `SELECT, INSERT` (append-only) on `SoftwareLicenseEvents`, with zero `DELETE`/`TRUNCATE` or DDL grants.

## 5. Approval Gate
No schema migration, API endpoint, or UI route will be built for software licensing until Goldtech/project owner explicitly reviews and approves this scope and role choice (`LicenseAdmin` vs `AssetAdmin`).
