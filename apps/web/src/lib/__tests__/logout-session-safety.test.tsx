import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
  advanceAuthSessionEpoch,
  apiClient,
  clearCachedCsrf,
  getAuthSessionEpoch,
  setOnUnauthorizedCallback,
} from "../api-client";
import {
  BroadcastChannelLike,
  LOGOUT_EVENT_STORAGE_KEY,
  LOGOUT_PENDING_RESTORE_WARNING,
  LOGOUT_PENDING_STORAGE_KEY,
  LOGOUT_UNCONFIRMED_WARNING,
  StorageLike,
  performExplicitLogin,
  performFailClosedLogout,
  performInitialSessionCheck,
  readLogoutPending,
  subscribeCrossTabAuth,
} from "../auth-session-storage";
import { LoginForm } from "../../components/auth/LoginForm";

let mockedAuthContext: Record<string, unknown> = {
  session: null,
  isLoading: false,
  logoutPending: false,
  logoutWarning: null,
  isRetryingLogout: false,
  login: vi.fn(),
  logout: vi.fn().mockResolvedValue(undefined),
  retryLogout: vi.fn().mockResolvedValue(undefined),
  isSupervisor: false,
  isTechnician: false,
  isRequester: false,
  isAssetAdmin: false,
  isServiceStaff: false,
  isAuthenticated: false,
};

vi.mock("../auth-context", () => ({
  useAuth: () => mockedAuthContext,
}));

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

function createFakeBroadcastBus() {
  const channels = new Set<{
    listeners: Set<(event: { data: unknown }) => void>;
    closed: boolean;
  }>();
  const createChannel = (): BroadcastChannelLike => {
    const entry = {
      listeners: new Set<(event: { data: unknown }) => void>(),
      closed: false,
    };
    channels.add(entry);
    return {
      postMessage(message: unknown) {
        for (const other of channels) {
          if (other === entry || other.closed) continue;
          for (const listener of other.listeners) {
            listener({ data: message });
          }
        }
      },
      addEventListener(_type, listener) {
        entry.listeners.add(listener);
      },
      removeEventListener(_type, listener) {
        entry.listeners.delete(listener);
      },
      close() {
        entry.closed = true;
        entry.listeners.clear();
        channels.delete(entry);
      },
    };
  };
  return { createChannel };
}

describe("F-06 — Fail-closed Web logout & cross-tab coordination", () => {
  beforeEach(() => {
    advanceAuthSessionEpoch({ abortInFlight: true });
    setOnUnauthorizedCallback(null);
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    clearCachedCsrf();
    setOnUnauthorizedCallback(null);
  });

  it("clears local state synchronously, aborts in-flight requests, and keeps logout-pending marker on offline/429/503 failure", async () => {
    const storage = createMemoryStorage();
    const failureModes: Array<() => Promise<Response>> = [
      () => Promise.reject(new TypeError("Failed to fetch")),
      async () =>
        new Response(JSON.stringify({ title: "Too Many Requests", status: 429 }), {
          status: 429,
          headers: { "Content-Type": "application/problem+json" },
        }),
      async () =>
        new Response(JSON.stringify({ title: "Service Unavailable", status: 503 }), {
          status: 503,
          headers: { "Content-Type": "application/problem+json" },
        }),
    ];

    for (const failLogout of failureModes) {
      let inFlightAborted = false;
      let inFlightSettled!: () => void;
      const fetchMock = vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
        const url = String(input);
        if (url.includes("/api/v1/tickets")) {
          return new Promise<Response>((_resolve, reject) => {
            init?.signal?.addEventListener("abort", () => {
              inFlightAborted = true;
              inFlightSettled();
              reject(new DOMException("Aborted", "AbortError"));
            });
          });
        }
        if (url.includes("/api/v1/auth/csrf")) {
          return Promise.resolve(
            new Response(JSON.stringify({ token: "csrf-for-logout" }), { status: 200 })
          );
        }
        if (url.includes("/api/v1/auth/logout")) {
          return failLogout();
        }
        return Promise.resolve(new Response("{}", { status: 200 }));
      });
      globalThis.fetch = fetchMock as typeof fetch;

      const inFlightWait = new Promise<void>((resolve) => {
        inFlightSettled = resolve;
      });
      const inFlightPromise = apiClient("/api/v1/tickets").catch(() => "aborted");

      let immediateCleared = false;
      let warningReceived: string | null = null;
      const epochBefore = getAuthSessionEpoch();

      const logoutPromise = performFailClosedLogout(
        {
          onImmediateLocalSignOut: () => {
            immediateCleared = true;
          },
          onRevocationConfirmed: () => {
            throw new Error("Should not confirm revocation on failure");
          },
          onRevocationUnconfirmed: (warning) => {
            warningReceived = warning;
          },
        },
        { storage }
      );

      expect(immediateCleared).toBe(true);
      expect(getAuthSessionEpoch()).toBe(epochBefore + 1);
      expect(readLogoutPending(storage)).toBe(true);

      await inFlightWait;
      expect(inFlightAborted).toBe(true);
      expect(await inFlightPromise).toBe("aborted");

      const result = await logoutPromise;
      expect(result.revoked).toBe(false);
      expect(result.warning).toBe(LOGOUT_UNCONFIRMED_WARNING);
      expect(warningReceived).toBe(LOGOUT_UNCONFIRMED_WARNING);
      expect(readLogoutPending(storage)).toBe(true);
      for (const [k, v] of storage.data.entries()) {
        expect(k).not.toMatch(/cookie|token|bearer/i);
        expect(v).not.toMatch(/__Host-Goldtech|Bearer/i);
      }
    }
  });

  it("retries logout once after CSRF refresh on 400 csrf_validation_failed and clears marker on 204 or 401", async () => {
    const storage = createMemoryStorage();
    let csrfCount = 0;
    let logoutCount = 0;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        csrfCount++;
        return new Response(JSON.stringify({ token: `csrf-${csrfCount}` }), { status: 200 });
      }
      if (url.includes("/api/v1/auth/logout")) {
        logoutCount++;
        const headers = init?.headers as Headers;
        if (logoutCount === 1) {
          expect(headers.get("X-CSRF-TOKEN")).toBe("csrf-1");
          return new Response(
            JSON.stringify({ title: "csrf_validation_failed", status: 400 }),
            { status: 400, headers: { "Content-Type": "application/problem+json" } }
          );
        }
        expect(headers.get("X-CSRF-TOKEN")).toBe("csrf-2");
        return new Response(null, { status: 204 });
      }
      return new Response("{}", { status: 404 });
    });
    globalThis.fetch = fetchMock as typeof fetch;

    let confirmed = false;
    const result = await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {},
        onRevocationConfirmed: () => {
          confirmed = true;
        },
        onRevocationUnconfirmed: () => {
          throw new Error("Expected revocation confirmation");
        },
      },
      { storage }
    );

    expect(result.revoked).toBe(true);
    expect(confirmed).toBe(true);
    expect(csrfCount).toBe(2);
    expect(logoutCount).toBe(2);
    expect(readLogoutPending(storage)).toBe(false);

    const alreadyRevokedFetch = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-3" }), { status: 200 });
      }
      return new Response(JSON.stringify({ title: "Unauthorized", status: 401 }), {
        status: 401,
      });
    });
    globalThis.fetch = alreadyRevokedFetch as typeof fetch;

    const res401 = await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {},
        onRevocationConfirmed: () => {},
        onRevocationUnconfirmed: () => {
          throw new Error("401 logout should be treated as revoked");
        },
      },
      { storage }
    );
    expect(res401.revoked).toBe(true);
    expect(readLogoutPending(storage)).toBe(false);
  });

  it("blocks silent auto-restore on reload/new tab when logout-pending marker is set, and clears it only on successful explicit login", async () => {
    const storage = createMemoryStorage();
    storage.setItem(LOGOUT_PENDING_STORAGE_KEY, "true");

    const fetchMock = vi.fn();
    globalThis.fetch = fetchMock as typeof fetch;

    let blockedWarning: string | null = null;
    const restoreOutcome = await performInitialSessionCheck(
      {
        onLogoutPendingBlocked: (warning) => {
          blockedWarning = warning;
        },
        onAuthenticated: () => {
          throw new Error("Must never auto-restore while logout-pending is set");
        },
        onUnauthenticated: () => {
          throw new Error("Should report blocked_logout_pending");
        },
      },
      { storage }
    );

    expect(restoreOutcome).toBe("blocked_logout_pending");
    expect(blockedWarning).toBe(LOGOUT_PENDING_RESTORE_WARNING);
    expect(fetchMock).not.toHaveBeenCalled();

    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ title: "Invalid credentials", status: 401 }), {
        status: 401,
      })
    );
    await expect(
      performExplicitLogin(
        "tech@goldtech.example",
        "wrong",
        {
          onLogoutPendingCleared: () => {
            throw new Error("Failed login must not clear logout-pending marker");
          },
          onAuthenticated: () => {},
        },
        { storage }
      )
    ).rejects.toThrow(ApiError);
    expect(readLogoutPending(storage)).toBe(true);

    fetchMock
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ expiresAt: "2026-12-31T00:00:00Z" }), { status: 200 })
      )
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ token: "fresh-csrf" }), { status: 200 })
      )
      .mockResolvedValueOnce(
        new Response(
          JSON.stringify({
            id: "11111111-2222-3333-4444-555555555555",
            roles: ["Technician"],
          }),
          { status: 200 }
        )
      );

    let cleared = false;
    let signedInUser: string | undefined;
    await performExplicitLogin(
      "tech@goldtech.example",
      "CorrectPassword123!",
      {
        onLogoutPendingCleared: () => {
          cleared = true;
        },
        onAuthenticated: (session) => {
          signedInUser = session.username;
        },
      },
      { storage }
    );

    expect(cleared).toBe(true);
    expect(readLogoutPending(storage)).toBe(false);
    expect(signedInUser).toBe("tech@goldtech.example");
  });

  it("propagates cross-tab logout via BroadcastChannel and storage events, and renders warning with Retry Sign Out on LoginForm", async () => {
    const storage = createMemoryStorage();
    const bus = createFakeBroadcastBus();
    const storageListeners = new Set<
      (event: { key: string | null; newValue: string | null }) => void
    >();

    const remotePendingFlags: boolean[] = [];
    let remoteConfirmations = 0;
    const unsubscribe = subscribeCrossTabAuth(
      {
        onRemoteLogout: (pending) => {
          remotePendingFlags.push(pending);
        },
        onRemoteLogoutConfirmed: () => {
          remoteConfirmations++;
        },
      },
      {
        storage,
        createChannel: bus.createChannel,
        addStorageListener: (listener) => {
          storageListeners.add(listener);
          return () => storageListeners.delete(listener);
        },
      }
    );

    globalThis.fetch = vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).includes("/api/v1/auth/csrf")) {
        return new Response(JSON.stringify({ token: "csrf-xtab" }), { status: 200 });
      }
      return new Response(null, { status: 204 });
    }) as typeof fetch;

    await performFailClosedLogout(
      {
        onImmediateLocalSignOut: () => {},
        onRevocationConfirmed: () => {},
        onRevocationUnconfirmed: () => {},
      },
      { storage, createChannel: bus.createChannel }
    );

    expect(remotePendingFlags.length).toBeGreaterThanOrEqual(1);
    expect(remotePendingFlags[0]).toBe(true);
    expect(remoteConfirmations).toBeGreaterThanOrEqual(1);

    // Storage event when logout-pending is already cleared reports pending=false
    for (const listener of storageListeners) {
      listener({ key: LOGOUT_EVENT_STORAGE_KEY, newValue: "logout:12345" });
    }
    expect(remotePendingFlags[remotePendingFlags.length - 1]).toBe(false);
    unsubscribe();

    mockedAuthContext = {
      ...mockedAuthContext,
      logoutPending: true,
      logoutWarning: LOGOUT_UNCONFIRMED_WARNING,
    };
    const html = renderToStaticMarkup(<LoginForm />);
    expect(html).toContain("Server sign-out confirmation pending");
    expect(html).toContain("Retry Sign Out");
    expect(html).toContain("session cookie was revoked");
  });
});
