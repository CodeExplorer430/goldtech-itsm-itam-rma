import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ThemeProvider } from "../lib/theme-context";
import {
  ApiError,
  advanceAuthSessionEpoch,
  clearCachedCsrf,
  getAuthSessionEpoch,
  setOnUnauthorizedCallback,
} from "../lib/api-client";
import {
  completeLocalSignOutAfterRevocation,
  performFailClosedLogout,
} from "../lib/auth-session-storage";
import {
  ORDINARY_ROLES,
  SECRET_OUTCOME_UNCERTAIN_MESSAGE,
  changeOwnPassword,
  createAccount,
  formatRedeemError,
  isReauthenticationRequired,
  issuePasswordResetCode,
  reauthenticateSession,
  redeemAccountActivation,
  redeemPasswordReset,
  reissueActivationCode,
  validateNewPasswordClient,
} from "../lib/accounts-api";
import { LoginForm } from "../components/auth/LoginForm";
import { Header } from "../components/layout/Header";
import { Sidebar } from "../components/layout/Sidebar";
import { ForgotPassword } from "../routes/Auth/ForgotPassword";
import { ResetPassword } from "../routes/Auth/ResetPassword";
import { ActivateAccount } from "../routes/Auth/ActivateAccount";
import { ProfileSecurity } from "../routes/Account/ProfileSecurity";
import { AccountList } from "../routes/AccountAdmin/AccountList";
import { AccountDetail } from "../routes/AccountAdmin/AccountDetail";
import { CreateAccountModal } from "../components/accounts/CreateAccountModal";
import { IssuedCodeModal } from "../components/accounts/IssuedCodeModal";
import { ReauthModal } from "../components/accounts/ReauthModal";
import { RmaRelease } from "../routes/RmaPortal/RmaRelease";
import { AssetCustodyForms } from "../routes/AssetAdmin/AssetDetailSections";
import { AuthContextValue } from "../lib/auth-context";
import { AccountResponsibilities, AccountSummary, CaseDto } from "../lib/types";
import fs from "node:fs";
import path from "node:path";

const ADMIN_ID = "00000000-0000-0000-0000-000000000010";
const ORDINARY_ID = "00000000-0000-0000-0000-000000000020";

const baseAuthState: AuthContextValue = {
  session: {
    id: ADMIN_ID,
    username: "bu.head",
    displayName: "Elena Cruz",
    department: "Operations",
    accessCategory: "Employee",
    accessExpiresAt: null,
    roles: ["AccountAdmin", "Requester"],
  },
  isLoading: false,
  login: vi.fn(),
  logout: vi.fn().mockResolvedValue(undefined),
  logoutAll: vi.fn().mockResolvedValue(undefined),
  clearLocalSession: vi.fn(),
  updateReauthenticatedAt: vi.fn(),
  isSupervisor: false,
  isTechnician: false,
  isRequester: true,
  isAssetAdmin: false,
  isServiceStaff: false,
  isAccountAdmin: true,
  isAuthenticated: true,
};

let currentAuthState: AuthContextValue = baseAuthState;

vi.mock("../lib/auth-context", () => ({
  useAuth: () => currentAuthState,
}));

const originalFetch = globalThis.fetch;

beforeEach(() => {
  currentAuthState = baseAuthState;
  advanceAuthSessionEpoch({ abortInFlight: true });
  clearCachedCsrf();
  setOnUnauthorizedCallback(null);
});

afterEach(() => {
  globalThis.fetch = originalFetch;
  clearCachedCsrf();
  setOnUnauthorizedCallback(null);
  vi.restoreAllMocks();
});

function renderWrapped(node: React.ReactElement, initialEntry = "/"): string {
  return renderToStaticMarkup(
    <ThemeProvider>
      <MemoryRouter initialEntries={[initialEntry]}>{node}</MemoryRouter>
    </ThemeProvider>
  );
}

function makeAccount(overrides?: Partial<AccountSummary>): AccountSummary {
  return {
    id: ORDINARY_ID,
    username: "alex.intern",
    displayName: "Alex Santos",
    department: "IT Support",
    supportedOrganization: "Goldtech",
    site: "HQ",
    accessCategory: "Intern",
    accessExpiresAt: "2027-06-30T17:00:00Z",
    enabled: true,
    pendingActivation: false,
    isLockedOut: false,
    isProtected: false,
    accountVersion: 3,
    roles: ["Requester", "Technician"],
    ...overrides,
  };
}

describe("Issue #163 — Recovery, Self-Service Security, Account Admin & Offboarding UI", () => {
  it("LoginForm includes Forgot password and Activate account links and ForgotPassword explains workplace recovery", () => {
    currentAuthState = { ...baseAuthState, session: null, isAuthenticated: false };
    const loginHtml = renderWrapped(<LoginForm />);
    expect(loginHtml).toContain('href="/forgot-password"');
    expect(loginHtml).toContain("Forgot password?");
    expect(loginHtml).toContain('href="/activate"');
    expect(loginHtml).toContain("Activate account");

    const forgotHtml = renderWrapped(<ForgotPassword />, "/forgot-password");
    expect(forgotHtml).toContain("I have a reset code");
    expect(forgotHtml).toContain('href="/reset-password"');
    expect(forgotHtml).toContain("Activate a new account");
    expect(forgotHtml).toContain('href="/activate"');
    expect(forgotHtml).toContain("Back to Sign In");
    expect(forgotHtml).toContain("does not send automated password reset emails or SMS");
  });

  it("ResetPassword & ActivateAccount validate NIST 15-char policy, mismatch, and call public endpoints without CSRF", async () => {
    expect(validateNewPasswordClient("short123", "short123")).toContain("at least 15 characters");
    expect(validateNewPasswordClient("correct-unique-passphrase-1", "different-passphrase-2")).toContain(
      "do not match"
    );
    expect(
      validateNewPasswordClient("alex.intern-very-long-passphrase", "alex.intern-very-long-passphrase", "alex.intern")
    ).toContain("must not contain your username");
    expect(
      validateNewPasswordClient("river-lantern-cedar-2026!", "river-lantern-cedar-2026!", "alex.intern")
    ).toBeNull();

    const resetHtml = renderWrapped(<ResetPassword />, "/reset-password");
    expect(resetHtml).toMatch(/autocomplete="one-time-code"/i);
    expect(resetHtml).toMatch(/autocomplete="new-password"/i);
    expect(resetHtml).toContain('aria-label="Show New Password"');
    expect(resetHtml).toContain("Minimum 15 characters");

    const activateHtml = renderWrapped(<ActivateAccount />, "/activate");
    expect(activateHtml).toContain("One-Time Activation Code");
    expect(activateHtml).toContain('aria-label="Show New Password"');

    const unauthCb = vi.fn();
    setOnUnauthorizedCallback(unauthCb);
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(null, { status: 204 }));
    globalThis.fetch = fetchMock;

    await redeemPasswordReset({
      username: "alex.intern",
      code: "ONE_TIME_RESET_CODE",
      newPassword: "river-lantern-cedar-2026!",
    });
    await redeemAccountActivation({
      username: "new.hire",
      code: "ONE_TIME_ACTIVATE_CODE",
      newPassword: "cedar-harbor-lantern-2026!",
    });

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(String(fetchMock.mock.calls[0]?.[0])).toBe("/api/v1/auth/reset-password");
    expect(String(fetchMock.mock.calls[1]?.[0])).toBe("/api/v1/auth/activate");
    const firstHeaders = fetchMock.mock.calls[0]?.[1]?.headers as Headers;
    expect(firstHeaders.get("X-CSRF-TOKEN")).toBeNull();
    expect(unauthCb).not.toHaveBeenCalled();

    const genericErr = formatRedeemError(
      new ApiError(400, { title: "Bad Request", status: 400, code: "invalid_or_expired_credential" }),
      "reset"
    );
    expect(genericErr).not.toContain("not found");
    expect(genericErr).toContain("Password reset could not be completed");

    const resetSrc = fs.readFileSync(
      path.resolve(__dirname, "../routes/Auth/ResetPassword.tsx"),
      "utf8"
    );
    expect(resetSrc).toContain("Continue to Sign In");
    expect(resetSrc).not.toContain("/api/v1/auth/login");
  });

  it("ProfileSecurity renders account metadata, change-password, logout-all, and security activity; revokes local session", async () => {
    const html = renderWrapped(
      <ProfileSecurity
        initialEvents={[
          {
            id: 11,
            actorId: ADMIN_ID,
            targetUserId: ADMIN_ID,
            action: "password_changed",
            result: "succeeded",
            detail: null,
            at: "2026-12-14T08:00:00Z",
          },
        ]}
      />,
      "/account"
    );
    expect(html).toContain("My Account &amp; Security");
    expect(html).toContain("bu.head");
    expect(html).toContain("Elena Cruz");
    expect(html).toContain("Operations");
    expect(html).toContain("Sign Out All Sessions");
    expect(html).toContain("Password changed");

    const headerHtml = renderWrapped(<Header />);
    expect(headerHtml).toContain('href="/account"');
    expect(headerHtml).toContain('aria-label="My Account"');

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-acct" }), { status: 200 });
      }
      return new Response(null, { status: 204 });
    });
    globalThis.fetch = fetchMock as typeof fetch;

    await changeOwnPassword({
      currentPassword: "old-password-value",
      newPassword: "river-lantern-cedar-2026!",
    });
    expect(fetchMock.mock.calls.some((c) => String(c[0]) === "/api/v1/auth/change-password")).toBe(true);

    const epochBefore = getAuthSessionEpoch();
    completeLocalSignOutAfterRevocation();
    expect(getAuthSessionEpoch()).toBe(epochBefore + 1);

    let clearedLocally = false;
    const logoutAllResult = await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {
          clearedLocally = true;
        },
        onRevocationConfirmed: () => {},
        onRevocationUnconfirmed: () => {},
      },
      {},
      { endpoint: "/api/v1/auth/logout-all" }
    );
    expect(clearedLocally).toBe(true);
    expect(logoutAllResult.revoked).toBe(true);
    expect(fetchMock.mock.calls.some((c) => String(c[0]) === "/api/v1/auth/logout-all")).toBe(true);
  });

  it("enforces AccountAdmin role guard in Sidebar, AccountList, and AccountDetail", () => {
    const adminSidebar = renderWrapped(<Sidebar />);
    expect(adminSidebar).toContain('href="/account"');
    expect(adminSidebar).toContain('href="/accounts"');
    expect(adminSidebar).toContain("Account Administration");

    currentAuthState = {
      ...baseAuthState,
      session: { id: ORDINARY_ID, username: "tech.user", roles: ["Technician"] },
      isTechnician: true,
      isRequester: false,
      isAccountAdmin: false,
    };

    const techSidebar = renderWrapped(<Sidebar />);
    expect(techSidebar).toContain('href="/account"');
    expect(techSidebar).not.toContain('href="/accounts"');

    const blockedListHtml = renderWrapped(<AccountList />, "/accounts");
    expect(blockedListHtml).toContain("Account Administration Restricted");

    const blockedDetailHtml = renderWrapped(
      <AccountDetail initialAccount={makeAccount()} />,
      `/accounts/${ORDINARY_ID}`
    );
    expect(blockedDetailHtml).toContain("Account Administration Restricted");
  });

  it("CreateAccountModal excludes AccountAdmin, IssuedCodeModal shows code once, and secret-issuing POSTs never auto-retry", async () => {
    const createHtml = renderWrapped(
      <CreateAccountModal
        isOpen={true}
        onClose={vi.fn()}
        onCreated={vi.fn()}
        onRequireReauth={vi.fn()}
      />
    );
    for (const role of ORDINARY_ROLES) {
      expect(createHtml).toContain(role);
    }
    expect(createHtml).not.toContain('value="AccountAdmin"');
    expect(createHtml).toContain("managed exclusively through the operator channel");

    const codeHtml = renderWrapped(
      <IssuedCodeModal
        issued={{
          purpose: "activation",
          username: "new.employee",
          code: "TEST_ONE_TIME_CODE_987654",
          expiresAt: "2026-12-15T00:00:00Z",
        }}
        onClose={vi.fn()}
      />
    );
    expect(codeHtml).toContain("Shown once — copy before closing");
    expect(codeHtml).toContain("TEST_ONE_TIME_CODE_987654");
    expect(codeHtml).toContain("Copy Code");

    // Verify 403 reauthentication_required detection & reauthenticate endpoint
    const reauthErr = new ApiError(403, {
      title: "Reauth required",
      status: 403,
      code: "reauthentication_required",
    });
    expect(isReauthenticationRequired(reauthErr)).toBe(true);
    expect(renderWrapped(<ReauthModal isOpen={true} onClose={vi.fn()} onConfirmed={vi.fn()} />)).toContain(
      "Confirm Your Password"
    );

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-admin" }), { status: 200 });
      }
      if (url.includes("/api/v1/auth/reauthenticate")) {
        return new Response(
          JSON.stringify({ reauthenticatedAt: "2026-12-14T10:00:00Z", expiresAt: "2026-12-14T10:15:00Z" }),
          { status: 200 }
        );
      }
      return new Response("Internal Error", { status: 500 });
    });
    globalThis.fetch = fetchMock as typeof fetch;

    const reauthRes = await reauthenticateSession("admin-current-pw");
    expect(reauthRes.reauthenticatedAt).toBe("2026-12-14T10:00:00Z");

    // Secret-issuing calls must never auto-retry on 500
    await expect(createAccount({ username: "jane.doe", roles: ["Requester"] })).rejects.toThrow(
      SECRET_OUTCOME_UNCERTAIN_MESSAGE
    );
    await expect(
      issuePasswordResetCode(ORDINARY_ID, 3, {
        verificationConfirmed: true,
        verificationChannel: "WalkIn",
      })
    ).rejects.toThrow(SECRET_OUTCOME_UNCERTAIN_MESSAGE);
    await expect(reissueActivationCode(ORDINARY_ID, 3)).rejects.toThrow(
      SECRET_OUTCOME_UNCERTAIN_MESSAGE
    );

    const createPosts = fetchMock.mock.calls.filter((c) => String(c[0]) === "/api/v1/accounts");
    const resetPosts = fetchMock.mock.calls.filter((c) =>
      String(c[0]).endsWith("/password-reset")
    );
    const actPosts = fetchMock.mock.calls.filter((c) => String(c[0]).endsWith("/activation"));
    expect(createPosts).toHaveLength(1);
    expect(resetPosts).toHaveLength(1);
    expect(actPosts).toHaveLength(1);
  });

  it("AccountDetail renders offboarding responsibility counts and locks protected/AccountAdmin/self targets read-only", () => {
    const resp: AccountResponsibilities = {
      activeTickets: 4,
      pendingTickets: 1,
      assignedAssets: 2,
      custodyAssets: 3,
      assignedRmaCases: 1,
      activeSessions: 2,
    };

    const ordinaryHtml = renderWrapped(
      <AccountDetail
        initialAccount={makeAccount()}
        initialResponsibilities={resp}
        initialEvents={[]}
      />,
      `/accounts/${ORDINARY_ID}`
    );
    expect(ordinaryHtml).toContain("Offboarding Responsibilities (Counts Only)");
    expect(ordinaryHtml).toContain("Active Tickets");
    expect(ordinaryHtml).toContain("Custody Equipment");
    expect(ordinaryHtml).toContain("Assigned RMA Cases");
    expect(ordinaryHtml).toContain("Issue One-Time Password Reset Code");
    expect(ordinaryHtml).toContain("Disable Account Immediately");

    const protectedHtml = renderWrapped(
      <AccountDetail
        initialAccount={makeAccount({ isProtected: true, roles: ["AccountAdmin"] })}
        initialResponsibilities={resp}
        initialEvents={[]}
      />,
      `/accounts/${ORDINARY_ID}`
    );
    expect(protectedHtml).toContain("Operator-Managed Account (Read-Only)");
    expect(protectedHtml).not.toContain("Disable Account Immediately");
    expect(protectedHtml).not.toContain("Issue One-Time Password Reset Code");
  });

  it("ACC-10: RmaRelease allows Supervisor Assessing handover with reason and AssetCustodyForms uses UserDirectoryPicker with clear-to-stock", () => {
    currentAuthState = {
      ...baseAuthState,
      isSupervisor: true,
      isAssetAdmin: true,
      isServiceStaff: true,
    };

    const assessingCase: CaseDto = {
      case: {
        id: "77777777-7777-7777-7777-777777777777",
        number: 42,
        productId: "88888888-8888-8888-8888-888888888888",
        intakeBy: ADMIN_ID,
        receivedAt: "2026-12-10T00:00:00Z",
        technicianId: ORDINARY_ID,
        status: "Assessing",
        reportedIssue: "Unit does not power on",
        intakeCondition: "Minor scuff",
        version: 4,
      },
      product: {
        customerReference: "CUST-100",
        model: "GT-Scanner-X",
        serialNumber: "SN-9991",
      },
      rma: {
        reference: "RMA-2026-0042",
      },
    };

    const rmaHtml = renderWrapped(
      <RmaRelease initialCaseDto={assessingCase} />,
      `/rma/release/${assessingCase.case.id}`
    );
    expect(rmaHtml).toContain("Hand Over / Reassign Technician");
    expect(rmaHtml).toContain('id="rma-assign-reason"');
    expect(rmaHtml).toContain("Save Technician Handover");

    const custodyHtml = renderWrapped(
      <AssetCustodyForms
        isAssetAdmin={true}
        isSupervisor={false}
        custodyUserId={ORDINARY_ID}
        selectedCustodianEntry={{
          id: ORDINARY_ID,
          username: "alex.intern",
          displayName: "Alex Santos",
        }}
        custodyNote=""
        isSubmittingCustody={false}
        onCustodyChange={vi.fn()}
        onCustodyNoteChange={vi.fn()}
        onSubmitCustody={vi.fn()}
        techAssignId=""
        selectedTechEntry={null}
        techAssignNote=""
        isSubmittingTech={false}
        onTechAssignChange={vi.fn()}
        onTechAssignNoteChange={vi.fn()}
        onSubmitTech={vi.fn()}
      />
    );
    expect(custodyHtml).toContain('role="combobox"');
    expect(custodyHtml).toContain('id="custody-user-id"');
    expect(custodyHtml).toContain("Alex Santos (alex.intern)");
    expect(custodyHtml).toContain('aria-label="Clear New Custodian (leave blank for stock)"');
  });
});
