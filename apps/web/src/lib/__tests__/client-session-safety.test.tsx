import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ApiError,
  advanceAuthSessionEpoch,
  apiClient,
  clearCachedCsrf,
  fetchCsrfToken,
  getAuthSessionEpoch,
  isValidUuid,
  resolveSafeApiUrl,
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
import { TicketDetail } from "../../routes/EmployeePortal/TicketDetail";
import { AssetDetail } from "../../routes/AssetAdmin/AssetDetail";
import { RmaRelease } from "../../routes/RmaPortal/RmaRelease";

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

describe("Web Client Session Safety (F-06, F-20, F-21)", () => {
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

  describe("F-06 — Fail-closed Web logout & cross-tab coordination", () => {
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

        // Synchronous guarantees BEFORE any await resolves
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
        // Never store tokens or cookies in storage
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

      // 401 on logout (already revoked on server) also clears pending marker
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

      // Failed explicit login MUST keep the logout-pending barrier intact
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

      // Successful explicit login clears the marker and establishes a fresh session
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

      let remoteLogouts = 0;
      let remoteConfirmations = 0;
      const unsubscribe = subscribeCrossTabAuth(
        {
          onRemoteLogout: () => {
            remoteLogouts++;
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

      expect(remoteLogouts).toBeGreaterThanOrEqual(1);
      expect(remoteConfirmations).toBeGreaterThanOrEqual(1);

      // Simulate storage event from another tab without BroadcastChannel
      for (const listener of storageListeners) {
        listener({ key: LOGOUT_EVENT_STORAGE_KEY, newValue: "logout:12345" });
      }
      expect(remoteLogouts).toBeGreaterThanOrEqual(2);
      unsubscribe();

      // Verify LoginForm renders warning alert and Retry Sign Out button when logoutPending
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

  describe("F-20 — CSRF bounded timeout, single-flight reuse, epoch binding & stale-token retry", () => {
    it("aborts stalled CSRF fetch after bounded timeout, cleans up single-flight state, and recovers on next call", async () => {
      vi.useFakeTimers();

      let callNum = 0;
      const fetchMock = vi.fn((_input: RequestInfo | URL, init?: RequestInit) => {
        callNum++;
        if (callNum === 1) {
          return new Promise<Response>((_resolve, reject) => {
            init?.signal?.addEventListener("abort", () => {
              reject(init.signal?.reason ?? new DOMException("Timed out", "TimeoutError"));
            });
          });
        }
        return Promise.resolve(
          new Response(JSON.stringify({ token: "recovered-csrf-token" }), { status: 200 })
        );
      });
      globalThis.fetch = fetchMock as typeof fetch;

      const p1 = fetchCsrfToken({ timeoutMs: 250 });
      const p2 = fetchCsrfToken({ timeoutMs: 250 });
      expect(fetchMock).toHaveBeenCalledTimes(1); // Single-flight reuse

      const handled1 = p1.catch((err) => err);
      const handled2 = p2.catch((err) => err);
      await vi.advanceTimersByTimeAsync(260);

      expect(await handled1).toBeInstanceOf(Error);
      expect(await handled2).toBeInstanceOf(Error);

      // Next call must NOT be deadlocked and must fetch fresh token
      const recovered = await fetchCsrfToken({ timeoutMs: 250 });
      expect(recovered).toBe("recovered-csrf-token");
      expect(fetchMock).toHaveBeenCalledTimes(2);
    });

    it("invalidates cached CSRF across auth session epochs and discards late responses from old epochs", async () => {
      let resolveOldCsrf!: (res: Response) => void;
      let callCount = 0;
      globalThis.fetch = vi.fn(() => {
        callCount++;
        if (callCount === 1) {
          return new Promise<Response>((resolve) => {
            resolveOldCsrf = resolve;
          });
        }
        return Promise.resolve(
          new Response(JSON.stringify({ token: "new-epoch-csrf" }), { status: 200 })
        );
      }) as typeof fetch;

      const oldFetch = fetchCsrfToken().catch((err) => err);
      advanceAuthSessionEpoch({ abortInFlight: true });

      // Late old-epoch response arrives after epoch changed
      resolveOldCsrf(new Response(JSON.stringify({ token: "stale-epoch-csrf" }), { status: 200 }));
      const oldResult = await oldFetch;
      expect(oldResult).toBeInstanceOf(Error);

      const newToken = await fetchCsrfToken();
      expect(newToken).toBe("new-epoch-csrf");
    });

    it("retries mutating POST once on explicit 400 csrf_validation_failed while preserving Idempotency-Key and If-Match, and never retries unrelated 400", async () => {
      let csrfCalls = 0;
      let postCalls = 0;
      const seenIdempKeys: Array<string | null> = [];
      const seenIfMatches: Array<string | null> = [];
      const seenCsrfHeaders: Array<string | null> = [];

      globalThis.fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = String(input);
        if (url.includes("/api/v1/auth/csrf")) {
          csrfCalls++;
          return new Response(JSON.stringify({ token: `csrf-v${csrfCalls}` }), { status: 200 });
        }
        postCalls++;
        const headers = init?.headers as Headers;
        seenIdempKeys.push(headers.get("Idempotency-Key"));
        seenIfMatches.push(headers.get("If-Match"));
        seenCsrfHeaders.push(headers.get("X-CSRF-TOKEN"));

        if (postCalls === 1) {
          return new Response(
            JSON.stringify({
              title: "csrf_validation_failed",
              status: 400,
              detail: "Antiforgery token expired",
            }),
            { status: 400, headers: { "Content-Type": "application/problem+json" } }
          );
        }
        return new Response(JSON.stringify({ id: "ok" }), {
          status: 200,
          headers: { ETag: '"6"' },
        });
      }) as typeof fetch;

      const res = await apiClient<{ id: string }>("/api/v1/tickets/11111111-2222-3333-4444-555555555555/close", {
        method: "POST",
        version: 5,
        idempotencyKey: "stable-key-abc",
      });

      expect(res.data.id).toBe("ok");
      expect(res.version).toBe(6);
      expect(csrfCalls).toBe(2);
      expect(postCalls).toBe(2);
      expect(seenCsrfHeaders).toEqual(["csrf-v1", "csrf-v2"]);
      expect(seenIdempKeys).toEqual(["stable-key-abc", "stable-key-abc"]);
      expect(seenIfMatches).toEqual(['"5"', '"5"']);

      // Unrelated 400 validation error must NOT retry or evict CSRF
      let validationPostCalls = 0;
      globalThis.fetch = vi.fn(async () => {
        validationPostCalls++;
        return new Response(
          JSON.stringify({
            title: "Bad Request",
            status: 400,
            code: "validation_error",
            detail: "Title is required",
          }),
          { status: 400, headers: { "Content-Type": "application/problem+json" } }
        );
      }) as typeof fetch;

      await expect(
        apiClient("/api/v1/tickets", {
          method: "POST",
          body: JSON.stringify({ title: "" }),
        })
      ).rejects.toMatchObject({ status: 400, code: "validation_error" });
      expect(validationPostCalls).toBe(1);
    });
  });

  describe("F-21 — Safe URL resolution and strict UUID route parameter validation", () => {
    it("rejects backslashes, traversal, encoded slashes, credentials, external origins, control chars, and non-API paths", () => {
      const maliciousEndpoints = [
        "",
        "   ",
        "/\\evil.com/api/v1/tickets",
        "\\evil.com/api/v1/tickets",
        "//evil.com/api/v1/tickets",
        "https://evil.example/api/v1/tickets",
        "https://user:pass@api.goldtech.local/api/v1/tickets",
        "/api/v1/tickets/..%2f..%2fadmin",
        "/api/v1/tickets/..%2Fadmin",
        "/api/v1/tickets/%5cadmin",
        "/api/v1/tickets/../../admin",
        "/api/v1/tickets/%2e%2e/admin",
        "/api/v1/tickets/./other",
        "/api/v1/tickets//other",
        "/api/v1/tickets\r\nX-Injected: 1",
        "/api/v1/tickets\u0000",
        "javascript:alert(1)",
        "ftp://api.goldtech.local/api/v1/tickets",
        "/admin/internal-config",
        "https://api.goldtech.local/admin/internal-config",
      ];

      for (const bad of maliciousEndpoints) {
        expect(() => resolveSafeApiUrl(bad, "https://api.goldtech.local"), bad).toThrow(ApiError);
        expect(() => resolveSafeApiUrl(bad, ""), bad).toThrow(ApiError);
      }

      expect(resolveSafeApiUrl("/api/v1/tickets?limit=25", "")).toBe("/api/v1/tickets?limit=25");
      expect(resolveSafeApiUrl("/health/live", "")).toBe("/health/live");
      expect(
        resolveSafeApiUrl(
          "/api/v1/assets/11111111-2222-3333-4444-555555555555",
          "https://api.goldtech.local/"
        )
      ).toBe("https://api.goldtech.local/api/v1/assets/11111111-2222-3333-4444-555555555555");
    });

    it("validates UUID route params and blocks invalid IDs in TicketDetail, AssetDetail, and RmaRelease", () => {
      expect(isValidUuid("11111111-2222-3333-4444-555555555555")).toBe(true);
      expect(isValidUuid("..%2f..%2fadmin")).toBe(false);
      expect(isValidUuid("not-a-uuid")).toBe(false);
      expect(isValidUuid("")).toBe(false);

      const fetchSpy = vi.fn();
      globalThis.fetch = fetchSpy as typeof fetch;

      const ticketHtml = renderToStaticMarkup(
        <MemoryRouter initialEntries={["/tickets/..%2fadmin"]}>
          <Routes>
            <Route path="/tickets/:id" element={<TicketDetail />} />
          </Routes>
        </MemoryRouter>
      );
      expect(ticketHtml).toContain("Invalid support request identifier.");

      const assetHtml = renderToStaticMarkup(
        <MemoryRouter initialEntries={["/assets/not-a-valid-uuid"]}>
          <Routes>
            <Route path="/assets/:id" element={<AssetDetail />} />
          </Routes>
        </MemoryRouter>
      );
      expect(assetHtml).toContain("Invalid equipment identifier.");

      const rmaHtml = renderToStaticMarkup(
        <MemoryRouter initialEntries={["/rma/release/bad-id-123"]}>
          <Routes>
            <Route path="/rma/release/:id" element={<RmaRelease />} />
          </Routes>
        </MemoryRouter>
      );
      expect(rmaHtml).toContain("Invalid service case identifier.");
      expect(rmaHtml).not.toContain("bad-id-123");
      expect(fetchSpy).not.toHaveBeenCalled();
    });
  });
});
