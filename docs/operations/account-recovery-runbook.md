# Administrator-Assisted Account Recovery & Protected Operator Runbook

- **Scope:** Goldtech International Distributors, Inc. — academic staging & pilot operations (`Issue #163`, `ACC-01`–`ACC-13`)
- **Primary Business Owner (Proposed, subject to approved company delegation):** Business Unit Head (with explicit delegated backup if authorized)
- **External Dependencies:** None — no paid email, SMS, or external enterprise identity provider is required.

---

## 1. Employee Forgotten-Password Recovery (Workplace Assisted Flow)

### Contact Channels
Employees who cannot sign in may contact an authorized `AccountAdmin` through established workplace channels:
- **Walk-in** (in person at the office / IT desk)
- **Telephone** (internal or verified company line)
- **VoIP** (internal extension)
- **Viber** (verified workplace contact thread)

### Mandatory Pre-Issuance Identity Verification
Before generating a one-time reset code, the `AccountAdmin` **must**:
1. Verify the requester's identity independently through the established workplace channel (e.g., face-to-face confirmation, callback on a known internal extension/directory number, or confirmation by the employee's direct supervisor).
2. **Never** ask for the employee's existing or previous password.
3. **Never** use security questions or collect government IDs, payroll details, or private identity documents.
4. **Never** store reset codes, passwords, or identity-verification documents inside support tickets, work logs, or public channels.

### Issuance & Handover Steps (Web Portal)
1. Sign in to the Goldtech Web Portal with an authorized `AccountAdmin` account and open **Account Administration** (`/accounts`).
2. Locate the employee's account, confirm it is **Active** (not Disabled, Expired, or Pending Activation — recovery never reactivates a disabled or expired account).
3. If your session is older than 15 minutes since last password confirmation, complete the **Reauthentication** prompt when requested.
4. Under **Recovery & Sessions**:
   - Check **"I verified this employee's identity through an approved workplace channel."** (enforced by API: `verificationConfirmed: true`).
   - Select the verification channel (`WalkIn`, `Phone`, `VoIP`, `Viber`, or `Other`) and enter a brief, non-sensitive reason (e.g., *"Verified at office desk"* — no secrets or personal IDs).
   - Click **Issue Password Reset Code**.
5. The portal displays the single-use code **once** (`Cache-Control: no-store`, valid for 20 minutes by default, configurable 15–30 minutes).
   - If the network fails and the outcome is uncertain, **do not auto-retry** — refresh the account status and explicitly issue a new code (which automatically revokes the superseded code).
6. Deliver the code privately through the verified workplace channel.
7. Instruct the employee to open the canonical trusted Web Portal `/reset-password` page (or click **Forgot password?** -> **I have a reset code** on Web, WPF Desktop, or Goldtech Field Android), enter their username, paste the one-time code, and choose a new **15+ character** password.
8. Confirm the employee signs in freshly (the system never auto-logs in after reset, and all prior sessions are revoked).

---

## 2. New Account Activation (Onboarding)

1. In **Account Administration** -> **Create Account**, enter username, minimal workplace metadata (`DisplayName`, `Department`, `SupportedOrganization`, `Site`, `AccessCategory`), optional `AccessExpiresAt` (for interns or temporary staff), and permitted ordinary roles (`Requester`, `Technician`, `Supervisor`, `AssetAdmin`, `ServiceStaff`).
2. The new account starts in `PendingActivation = true` with no reusable administrator-chosen password and receives a single-use **24-hour** activation code.
3. Deliver the activation code privately to the employee; the employee completes `/activate` to choose their own 15+ character password.
4. If the code expires before use, use **Reissue Activation Code** (revokes the prior code).

---

## 3. Initial Fictional `AccountAdmin` Bootstrap & Protected Operator Recovery (`--provision` / `--account-op`)

Ordinary `AccountAdmin` users **cannot** create, promote, reset, disable, or modify `AccountAdmin` or `IsProtected = true` accounts through HTTP (enforced by API policy and PostgreSQL triggers `trg_guard_account_admin_membership`, `trg_guard_protected_users`, `trg_guard_protected_account_credentials`).

### Rules for Staging Bootstrap (Section 13)
- Do **not** automatically promote an existing supervisor or technician during schema migration.
- Provision the first synthetic `AccountAdmin` account only under explicit separate owner approval using unique synthetic credentials stored outside the repository (mode `0600` owner-only storage).
- Never publish or commit credentials or real employee identities.

### Operator Commands (Run with Database-Owner Connection Only)

**Provision initial synthetic `AccountAdmin`:**
```bash
GOLDTECH_PILOT_USERNAME="acct-admin-01@goldtech.example" \
GOLDTECH_PILOT_PASSWORD="<unique-15plus-char-synthetic-secret>" \
GOLDTECH_PILOT_ROLES="AccountAdmin,Requester" \
GOLDTECH_PILOT_DISPLAY_NAME="Synthetic Business Unit Head" \
GOLDTECH_PILOT_PROTECTED="true" \
dotnet Goldtech.Api.dll --provision
```

**Promote, demote, unlock, disable/enable, or emergency-reset a protected account (`--account-op`):**
```bash
# Promote existing user (sets IsProtected=true, adds AccountAdmin, revokes ALL prior sessions & recovery/activation codes)
GOLDTECH_ACCOUNT_OP_ACTION="promote-account-admin" \
GOLDTECH_PILOT_USERNAME="delegated-admin@goldtech.example" \
dotnet Goldtech.Api.dll --account-op

# Emergency last-admin password reset (rotates SecurityStamp, clears lockout, revokes all sessions & codes)
GOLDTECH_ACCOUNT_OP_ACTION="reset-password" \
GOLDTECH_PILOT_USERNAME="acct-admin-01@goldtech.example" \
GOLDTECH_PILOT_PASSWORD="<fresh-15plus-char-synthetic-secret>" \
dotnet Goldtech.Api.dll --account-op

# Unlock / Enable / Disable / Demote (disable & demote block removing the last active AccountAdmin unless --allow-last-admin is passed)
GOLDTECH_ACCOUNT_OP_ACTION="unlock" \
GOLDTECH_PILOT_USERNAME="acct-admin-01@goldtech.example" \
dotnet Goldtech.Api.dll --account-op
```

### Operator Audit Attribution & Last-Administrator Concurrency Safeguards
- **Last-usable-administrator serialization:** `--account-op` (`promote-account-admin`, `demote-account-admin`, `disable`, `enable`, `unlock`) acquires PostgreSQL transaction advisory lock `goldtech/operator/account-admin-lifecycle-v1` before locking `AspNetUsers` so simultaneous `disable`/`demote-account-admin` runs against two different administrators cannot leave zero usable `AccountAdmin` accounts. Locked-out, expired, pending-activation, and disabled administrators are excluded from the usable count. Emergency override requires explicit `--allow-last-admin`.
- **Honest operator attribution:** Without fabricating an application employee identity, CLI commands tag every `SecurityEvents.Detail` with `origin=operator_cli` (displayed in the Web UI as **Infrastructure Operator (CLI)** rather than user self-action) while preserving historical `ActorId` foreign-key integrity.

### Post-Restore Credential, Session & Historical-State Security Procedure (`ACC-12`)
Reviewed forward recovery (`compatible-image` or `forward-fix`) is always preferred over point-in-time backup restoration. During restore verification (`verify_restore` in `populated_restore.py`), the operator first verifies exact data, ownership, and ACL preservation against the source backup without mutating it, and then executes the separate fail-closed `invalidate_restored_credentials_and_sessions` phase (verifying zero remaining `Sessions`, zero active `AccountCredentials` when present, and rotated `SecurityStamp` values; 9-migration backups without `AccountCredentials` purge `Sessions` and rotate stamps prior to applying the 10th migration). Before reopening traffic after any real backup restoration, operators must also review and re-apply any post-backup password resets, account disablements, or role revocations so historical password hashes, re-enabled offboarded accounts, or old role memberships are not inadvertently reinstated.
