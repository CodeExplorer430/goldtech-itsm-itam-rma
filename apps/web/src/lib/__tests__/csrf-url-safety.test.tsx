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
  isValidUuid,
  resolveSafeApiUrl,
  setOnUnauthorizedCallback,
} from "../api-client";
import { TicketDetail } from "../../routes/EmployeePortal/TicketDetail";
import { AssetDetail } from "../../routes/AssetAdmin/AssetDetail";
import { RmaRelease } from "../../routes/RmaPortal/RmaRelease";

vi.mock("../auth-context", () => ({
  useAuth: () => ({
    session: null,
    isLoading: false,
    login: vi.fn(),
    logout: vi.fn().mockResolvedValue(undefined),
    isSupervisor: false,
    isTechnician: false,
    isRequester: false,
    isAssetAdmin: false,
    isServiceStaff: false,
    isAuthenticated: false,
  }),
}));

describe("F-20 & F-21 — CSRF Recovery and Safe URL Resolution", () => {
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
    expect(fetchMock).toHaveBeenCalledTimes(1);

    const handled1 = p1.catch((err) => err);
    const handled2 = p2.catch((err) => err);
    await vi.advanceTimersByTimeAsync(260);

    expect(await handled1).toBeInstanceOf(Error);
    expect(await handled2).toBeInstanceOf(Error);

    const recovered = await fetchCsrfToken({ timeoutMs: 250 });
    expect(recovered).toBe("recovered-csrf-token");
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("short-circuits fetchCsrfToken immediately on pre-aborted signal with zero fetch calls", async () => {
    const fetchMock = vi.fn();
    globalThis.fetch = fetchMock as typeof fetch;

    const controller = new AbortController();
    controller.abort(new DOMException("Pre-aborted", "AbortError"));

    await expect(fetchCsrfToken({ signal: controller.signal })).rejects.toThrow("Pre-aborted");
    expect(fetchMock).not.toHaveBeenCalled();

    // Subsequent valid call still succeeds cleanly
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ token: "fresh-after-preabort" }), { status: 200 })
    );
    expect(await fetchCsrfToken()).toBe("fresh-after-preabort");
    expect(fetchMock).toHaveBeenCalledTimes(1);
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

    resolveOldCsrf(new Response(JSON.stringify({ token: "stale-epoch-csrf" }), { status: 200 }));
    expect(await oldFetch).toBeInstanceOf(Error);

    expect(await fetchCsrfToken()).toBe("new-epoch-csrf");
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

    const res = await apiClient<{ id: string }>(
      "/api/v1/tickets/11111111-2222-3333-4444-555555555555/close",
      {
        method: "POST",
        version: 5,
        idempotencyKey: "stable-key-abc",
      }
    );

    expect(res.data.id).toBe("ok");
    expect(res.version).toBe(6);
    expect(csrfCalls).toBe(2);
    expect(postCalls).toBe(2);
    expect(seenCsrfHeaders).toEqual(["csrf-v1", "csrf-v2"]);
    expect(seenIdempKeys).toEqual(["stable-key-abc", "stable-key-abc"]);
    expect(seenIfMatches).toEqual(['"5"', '"5"']);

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

  it("rejects backslashes, traversal, encoded slashes, credentials, external origins, control chars, basePrefix escapes, and non-API paths", () => {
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

    // Rejects absolute URLs that escape a configured basePrefix path
    expect(() =>
      resolveSafeApiUrl(
        "https://api.goldtech.local/api/v1/tickets",
        "https://api.goldtech.local/portal"
      )
    ).toThrow(ApiError);
    expect(
      resolveSafeApiUrl(
        "https://api.goldtech.local/portal/api/v1/tickets",
        "https://api.goldtech.local/portal"
      )
    ).toBe("https://api.goldtech.local/portal/api/v1/tickets");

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
