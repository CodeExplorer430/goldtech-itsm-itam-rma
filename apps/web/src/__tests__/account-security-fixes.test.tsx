import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import path from "node:path";
import { ThemeProvider } from "../lib/theme-context";
import {
  ApiError,
  advanceAuthSessionEpoch,
  apiClient,
  clearCachedCsrf,
  fetchCsrfToken,
  setOnUnauthorizedCallback,
} from "../lib/api-client";
import * as accountsApi from "../lib/accounts-api";
import {
  VERIFICATION_CHANNELS,
  classifyPasswordAuthError,
  createAccount,
  formatAccountAdminError,
  formatSecurityEventAction,
  formatSecurityEventActor,
  issuePasswordResetCode,
} from "../lib/accounts-api";
import {
  StorageLike,
  performFailClosedLogout,
  readLogoutPending,
  readLogoutPendingEndpoint,
} from "../lib/auth-session-storage";
import { AccountDetail } from "../routes/AccountAdmin/AccountDetail";
import { PasswordResetVerificationBox } from "../routes/AccountAdmin/AccountDetailSections";
import { AuthContextValue } from "../lib/auth-context";
import { AccountSummary } from "../lib/types";

const ADMIN_ID = "00000000-0000-0000-0000-000000000010";
const ORDINARY_ID = "00000000-0000-0000-0000-000000000020";

const authState: AuthContextValue = {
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
  retryLogout: vi.fn().mockResolvedValue(undefined),
  isSupervisor: false,
  isTechnician: false,
  isRequester: true,
  isAssetAdmin: false,
  isServiceStaff: false,
  isAccountAdmin: true,
  isAuthenticated: true,
};

vi.mock("../lib/auth-context", () => ({
  useAuth: () => authState,
}));

const originalFetch = globalThis.fetch;

function createMemoryStorage(): StorageLike & { data: Map<string, string> } {
  const data = new Map<string, string>();
  return {
    data,
    getItem: (key) => data.get(key) ?? null,
    setItem: (key, value) => {
      data.set(key, value);
    },
    removeItem: (key) => {
      data.delete(key);
    },
  };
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

function renderWrapped(node: React.ReactElement, initialEntry = "/"): string {
  return renderToStaticMarkup(
    <ThemeProvider>
      <MemoryRouter initialEntries={[initialEntry]}>{node}</MemoryRouter>
    </ThemeProvider>
  );
}

beforeEach(() => {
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

describe("AG-SPEC-AUDIT Security & UX Fixes", () => {
  it("requires workplace verification checkbox for password reset and sends { verificationConfirmed, verificationChannel, reason } without Idempotency-Key", async () => {
    const detailHtml = renderWrapped(
      <AccountDetail
        initialAccount={makeAccount()}
        initialResponsibilities={{
          activeTickets: 0,
          pendingTickets: 0,
          assignedAssets: 0,
          custodyAssets: 0,
          assignedRmaCases: 0,
          activeSessions: 1,
        }}
        initialEvents={[]}
      />,
      `/accounts/${ORDINARY_ID}`
    );

    expect(detailHtml).toContain('id="reset-verification-confirmed"');
    expect(detailHtml).toContain("I verified this employee&#x27;s identity through an approved workplace channel");
    expect(detailHtml).toContain('id="reset-verification-channel"');
    for (const ch of VERIFICATION_CHANNELS) {
      expect(detailHtml).toContain(`value="${ch}"`);
    }
    expect(detailHtml).toContain('id="reset-verification-reason"');
    expect(detailHtml).toContain('maxLength="120"');
    expect(detailHtml).toMatch(/<button[^>]*disabled=""[^>]*>.*Issue One-Time Password Reset Code/s);

    const enabledBoxHtml = renderToStaticMarkup(
      <PasswordResetVerificationBox
        state={{ confirmed: true, channel: "VoIP", reason: "Verified on VoIP call" }}
        busyAction={null}
        onChange={vi.fn()}
        onIssue={vi.fn()}
      />
    );
    expect(enabledBoxHtml).not.toMatch(/<button[^>]*disabled=""[^>]*>.*Issue One-Time Password Reset Code/s);

    let capturedBody: string | undefined;
    let capturedHeaders: Headers | undefined;
    globalThis.fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-reset-ok" }), { status: 200 });
      }
      capturedBody = typeof init?.body === "string" ? init.body : undefined;
      capturedHeaders = init?.headers as Headers;
      return new Response(
        JSON.stringify({ code: "RESET-CODE-1", expiresAt: "2026-12-15T00:00:00Z", purpose: "password_reset" }),
        { status: 200, headers: { ETag: '"4"' } }
      );
    }) as typeof fetch;

    const res = await issuePasswordResetCode(ORDINARY_ID, 3, {
      verificationConfirmed: true,
      verificationChannel: "VoIP",
      reason: "  Verified via company VoIP  ",
    });

    expect(res.data.code).toBe("RESET-CODE-1");
    expect(res.version).toBe(4);
    expect(capturedHeaders?.get("If-Match")).toBe('"3"');
    expect(capturedHeaders?.get("Idempotency-Key")).toBeNull();
    expect(JSON.parse(capturedBody ?? "{}")).toEqual({
      verificationConfirmed: true,
      verificationChannel: "VoIP",
      reason: "Verified via company VoIP",
    });
  });

  it("preserves /api/v1/auth/logout-all when unconfirmed so retryLogout never downgrades to single-session /logout", async () => {
    const storage = createMemoryStorage();
    const calledUrls: string[] = [];
    let attempt = 0;

    globalThis.fetch = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      calledUrls.push(url);
      if (url.includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-logout-all" }), { status: 200 });
      }
      attempt += 1;
      if (attempt === 1) {
        return new Response(JSON.stringify({ title: "Service Unavailable", status: 503 }), {
          status: 503,
        });
      }
      return new Response(null, { status: 204 });
    }) as typeof fetch;

    const firstResult = await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {},
        onRevocationConfirmed: () => {
          throw new Error("Expected unconfirmed logout-all");
        },
        onRevocationUnconfirmed: () => {},
      },
      { storage },
      { endpoint: "/api/v1/auth/logout-all" }
    );

    expect(firstResult.revoked).toBe(false);
    expect(readLogoutPending(storage)).toBe(true);
    expect(readLogoutPendingEndpoint(storage)).toBe("/api/v1/auth/logout-all");

    const retryEndpoint = readLogoutPendingEndpoint(storage);
    const retryResult = await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {},
        onRevocationConfirmed: () => {},
        onRevocationUnconfirmed: () => {
          throw new Error("Expected retry confirmation");
        },
      },
      { storage },
      { endpoint: retryEndpoint }
    );

    expect(retryResult.revoked).toBe(true);
    expect(readLogoutPending(storage)).toBe(false);
    expect(readLogoutPendingEndpoint(storage)).toBe("/api/v1/auth/logout");
    expect(calledUrls.filter((u) => u.includes("/api/v1/auth/logout-all"))).toHaveLength(2);
    expect(calledUrls.some((u) => u.endsWith("/api/v1/auth/logout"))).toBe(false);

    const authContextSrc = fs.readFileSync(
      path.resolve(__dirname, "../lib/auth-context.tsx"),
      "utf8"
    );
    expect(authContextSrc).toContain("pendingLogoutEndpointRef");
    expect(authContextSrc).toContain("executeLogout(pendingLogoutEndpointRef.current)");
    expect(authContextSrc).not.toContain("retryLogout: logout");
  });

  it("distinguishes 401 wrong-password from 401 expired/revoked session and clears local session on reset/activation", () => {
    const opts = {
      wrongPasswordMessage: "Current password is incorrect.",
      fallbackMessage: "Password could not be updated.",
      networkErrorMessage: "Network failure.",
    };

    expect(
      classifyPasswordAuthError(
        new ApiError(401, { title: "Unauthorized", status: 401, code: "invalid_current_password" }),
        opts
      )
    ).toEqual({ kind: "error", message: "Current password is incorrect." });

    expect(
      classifyPasswordAuthError(
        new ApiError(401, { title: "Unauthorized", status: 401, code: "invalid_credentials" }),
        opts
      )
    ).toEqual({ kind: "error", message: "Current password is incorrect." });

    expect(
      classifyPasswordAuthError(
        new ApiError(401, { title: "Unauthorized", status: 401 }),
        opts
      )
    ).toEqual({ kind: "session_expired" });

    expect(
      classifyPasswordAuthError(
        new ApiError(401, { title: "Unauthorized", status: 401, code: "session_revoked" }),
        opts
      )
    ).toEqual({ kind: "session_expired" });

    const profileSrc = fs.readFileSync(
      path.resolve(__dirname, "../routes/Account/ProfileSecurity.tsx"),
      "utf8"
    );
    const reauthSrc = fs.readFileSync(
      path.resolve(__dirname, "../components/accounts/ReauthModal.tsx"),
      "utf8"
    );
    const resetSrc = fs.readFileSync(
      path.resolve(__dirname, "../routes/Auth/ResetPassword.tsx"),
      "utf8"
    );
    const activateSrc = fs.readFileSync(
      path.resolve(__dirname, "../routes/Auth/ActivateAccount.tsx"),
      "utf8"
    );
    expect(profileSrc).toContain('outcome.kind === "session_expired"');
    expect(profileSrc).toContain("clearLocalSession?.()");
    expect(reauthSrc).toContain('outcome.kind === "session_expired"');
    expect(reauthSrc).toContain("clearLocalSession?.()");
    expect(resetSrc).toContain("clearLocalSession?.()");
    expect(activateSrc).toContain("clearLocalSession?.()");
  });

  it("invokes unauthorized callback and throws 401 ApiError on 401 from fetchCsrfToken and postSecretIssuingEndpoint, and removes logoutAllSessions", async () => {
    expect("logoutAllSessions" in accountsApi).toBe(false);

    // Case 1: fetchCsrfToken gets 401 -> invokes callback and throws 401 ApiError (not 400 csrf_token_missing)
    const unauthCb1 = vi.fn();
    setOnUnauthorizedCallback(unauthCb1);
    globalThis.fetch = vi.fn(async () => new Response(JSON.stringify({ title: "Unauthorized", status: 401 }), { status: 401 })) as typeof fetch;

    let csrfErr: unknown;
    try {
      await fetchCsrfToken();
    } catch (err) {
      csrfErr = err;
    }
    expect(csrfErr).toBeInstanceOf(ApiError);
    expect((csrfErr as ApiError).status).toBe(401);
    expect((csrfErr as ApiError).code).not.toBe("csrf_token_missing");
    expect(unauthCb1).toHaveBeenCalledTimes(1);

    // Case 2: apiClient mutation when CSRF returns 401 -> preserves 401 ApiError
    const unauthCb2 = vi.fn();
    setOnUnauthorizedCallback(unauthCb2);
    let mutErr: unknown;
    try {
      await apiClient("/api/v1/tickets", { method: "POST", body: "{}" });
    } catch (err) {
      mutErr = err;
    }
    expect(mutErr).toBeInstanceOf(ApiError);
    expect((mutErr as ApiError).status).toBe(401);
    expect(unauthCb2).toHaveBeenCalledTimes(1);

    // Case 3: postSecretIssuingEndpoint receives 401 -> clears cached CSRF and invokes unauthorized callback
    const unauthCb3 = vi.fn();
    setOnUnauthorizedCallback(unauthCb3);
    let csrfCalls = 0;
    globalThis.fetch = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        csrfCalls += 1;
        return new Response(JSON.stringify({ token: `csrf-${csrfCalls}` }), { status: 200 });
      }
      return new Response(JSON.stringify({ title: "Unauthorized", status: 401 }), { status: 401 });
    }) as typeof fetch;

    let secretErr: unknown;
    try {
      await createAccount({ username: "revoked.test", roles: ["Requester"] });
    } catch (err) {
      secretErr = err;
    }
    expect(secretErr).toBeInstanceOf(ApiError);
    expect((secretErr as ApiError).status).toBe(401);
    expect(unauthCb3).toHaveBeenCalledTimes(1);

    // Cached CSRF must have been cleared by the 401 response
    const freshToken = await fetchCsrfToken();
    expect(freshToken).toBe("csrf-2");
    expect(csrfCalls).toBe(2);
  });

  it("maps all audit security event actions and verification/concurrency error codes to friendly labels", () => {
    const expectedActions = [
      "provision",
      "password_change_failed",
      "reauthentication_failed",
      "protected_account_denied",
      "password_reset_failed",
      "activation_failed",
      "operator_promoted_account_admin",
      "operator_demoted_account_admin",
      "operator_reset_password",
      "operator_disabled_account",
      "operator_enabled_account",
      "operator_unlocked_account",
    ];
    for (const action of expectedActions) {
      const label = formatSecurityEventAction(action);
      expect(label).not.toBe(action.replace(/_/g, " "));
      expect(label.length).toBeGreaterThan(5);
    }

    const verifyErr = formatAccountAdminError(
      new ApiError(400, { title: "Bad Request", status: 400, code: "verification_required" }),
      "Fallback"
    );
    expect(verifyErr).toContain("approved workplace channel");

    const concurrentErr = formatAccountAdminError(
      new ApiError(409, { title: "Conflict", status: 409, code: "concurrent_account_change" }),
      "Fallback"
    );
    expect(concurrentErr).toContain("Refresh the account details");

    expect(
      formatSecurityEventActor({
        action: "operator_reset_password",
        actorId: "u-1",
        targetUserId: "u-1",
        detail: "origin=operator_cli",
      })
    ).toBe("Infrastructure Operator (CLI)");
    expect(
      formatSecurityEventActor({
        action: "account_disabled",
        actorId: "admin-1",
        targetUserId: "u-1",
        detail: "origin=operator_cli;spoofed",
      })
    ).toBe("Account Administrator");
    expect(
      formatSecurityEventActor({
        action: "password_changed",
        actorId: "u-1",
        targetUserId: "u-1",
        detail: null,
      })
    ).toBe("Self");
  });
});
