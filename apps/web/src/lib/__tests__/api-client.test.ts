import { describe, it, expect, beforeEach, vi } from "vitest";
import {
  apiClient,
  clearCachedCsrf,
  setOnUnauthorizedCallback,
  ApiError,
  formatApiError,
  resolveSafeApiUrl,
  MAX_IDEMPOTENCY_KEY_LENGTH,
} from "../api-client";

describe("apiClient", () => {
  beforeEach(() => {
    clearCachedCsrf();
    vi.restoreAllMocks();
  });

  it("fetches and caches CSRF token on mutating POST requests", async () => {
    const fetchMock = vi.fn();
    // 1st call: CSRF token fetch
    fetchMock.mockResolvedValueOnce({
      ok: true,
      status: 200,
      json: async () => ({ token: "test-csrf-token-123" }),
    });
    // 2nd call: Mutating POST request
    fetchMock.mockResolvedValueOnce({
      ok: true,
      status: 200,
      headers: new Headers({ ETag: '"1"' }),
      json: async () => ({ id: "tkt_1", title: "New Ticket" }),
    });

    globalThis.fetch = fetchMock;

    const res = await apiClient("/api/v1/tickets", {
      method: "POST",
      body: JSON.stringify({ title: "New Ticket" }),
    });

    expect(res.data).toEqual({ id: "tkt_1", title: "New Ticket" });
    expect(res.version).toBe(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);

    // Verify CSRF URL and headers on the POST call
    const postCallArgs = fetchMock.mock.calls[1];
    const postHeaders = postCallArgs[1].headers as Headers;
    expect(postHeaders.get("X-CSRF-TOKEN")).toBe("test-csrf-token-123");
    expect(postHeaders.get("Idempotency-Key")).toBeTruthy();
    expect(postHeaders.get("Content-Type")).toBe("application/json");
  });

  it("attaches If-Match header when version is supplied", async () => {
    const fetchMock = vi.fn();
    // CSRF fetch
    fetchMock.mockResolvedValueOnce({
      ok: true,
      status: 200,
      json: async () => ({ token: "token-abc" }),
    });
    // Ticket close
    fetchMock.mockResolvedValueOnce({
      ok: true,
      status: 200,
      headers: new Headers({ ETag: '"3"' }),
      json: async () => ({ id: "tkt_1", status: "Closed", version: 3 }),
    });

    globalThis.fetch = fetchMock;

    const res = await apiClient("/api/v1/tickets/tkt_1/close", {
      method: "POST",
      version: 2,
    });

    expect(res.version).toBe(3);
    const postCallArgs = fetchMock.mock.calls[1];
    const postHeaders = postCallArgs[1].headers as Headers;
    expect(postHeaders.get("If-Match")).toBe('"2"');
  });

  it("triggers onUnauthorizedCallback and throws ApiError on 401", async () => {
    const unauthorizedCb = vi.fn();
    setOnUnauthorizedCallback(unauthorizedCb);

    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 401,
      statusText: "Unauthorized",
      json: async () => ({
        type: "https://tools.ietf.org/html/rfc7235#section-3.1",
        title: "Unauthorized",
        status: 401,
        code: "unauthorized",
        detail: "Session expired",
      }),
    });
    globalThis.fetch = fetchMock;

    await expect(apiClient("/api/v1/auth/me")).rejects.toThrow(ApiError);
    expect(unauthorizedCb).toHaveBeenCalledTimes(1);
  });

  it("throws ApiError on 403 Forbidden with problem details", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 403,
      statusText: "Forbidden",
      json: async () => ({
        title: "Forbidden",
        status: 403,
        code: "manual_intake_forbidden",
        detail: "Supervisor role required for manual intake",
      }),
    });
    globalThis.fetch = fetchMock;

    try {
      await apiClient("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify({ title: "Test" }),
        skipCsrf: true,
      });
      expect.fail("Expected ApiError to be thrown");
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiErr = err as ApiError;
      expect(apiErr.status).toBe(403);
      expect(apiErr.code).toBe("manual_intake_forbidden");
      expect(apiErr.message).toBe("Supervisor role required for manual intake");
    }
  });

  it("throws ApiError on 409 Conflict", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 409,
      statusText: "Conflict",
      json: async () => ({
        title: "Conflict",
        status: 409,
        code: "invalid_transition",
        detail: "Cannot close ticket in current status",
      }),
    });
    globalThis.fetch = fetchMock;

    try {
      await apiClient("/api/v1/tickets/1/close", { method: "POST", skipCsrf: true });
      expect.fail("Expected ApiError");
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiErr = err as ApiError;
      expect(apiErr.status).toBe(409);
      expect(apiErr.code).toBe("invalid_transition");
    }
  });

  it("throws ApiError on 412 Stale Version (Precondition Failed)", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 412,
      statusText: "Precondition Failed",
      json: async () => ({
        title: "Precondition Failed",
        status: 412,
        code: "stale_version",
        detail: "Ticket was modified by another user. Reload and try again.",
      }),
    });
    globalThis.fetch = fetchMock;

    try {
      await apiClient("/api/v1/tickets/1/start", {
        method: "POST",
        version: 1,
        skipCsrf: true,
      });
      expect.fail("Expected ApiError");
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiErr = err as ApiError;
      expect(apiErr.status).toBe(412);
      expect(apiErr.code).toBe("stale_version");
    }
  });

  it("throws ApiError on 428 Precondition Required", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 428,
      statusText: "Precondition Required",
      json: async () => ({
        title: "Precondition Required",
        status: 428,
        code: "precondition_required",
        detail: "If-Match header with expected version is required",
      }),
    });
    globalThis.fetch = fetchMock;

    try {
      await apiClient("/api/v1/tickets/1/start", {
        method: "POST",
        skipCsrf: true,
      });
      expect.fail("Expected ApiError");
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiErr = err as ApiError;
      expect(apiErr.status).toBe(428);
      expect(apiErr.code).toBe("precondition_required");
    }
  });

  it("fails closed with csrf_token_missing when CSRF token fetch fails", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: false,
      status: 500,
      statusText: "Internal Server Error",
    });
    globalThis.fetch = fetchMock;

    try {
      await apiClient("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify({ title: "Test" }),
      });
      expect.fail("Expected ApiError to be thrown");
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiErr = err as ApiError;
      expect(apiErr.status).toBe(400);
      expect(apiErr.code).toBe("csrf_token_missing");
      // Verify that the actual mutation was NOT dispatched
      expect(fetchMock).toHaveBeenCalledTimes(1);
    }
  });

  it("fails when network connection fails", async () => {
    const fetchMock = vi.fn().mockRejectedValueOnce(new TypeError("Failed to fetch"));
    globalThis.fetch = fetchMock;

    await expect(apiClient("/api/v1/tickets", { skipCsrf: true })).rejects.toThrow(
      "Failed to fetch"
    );
  });

  it("enforces max 128-character nonblank Idempotency-Key on POST requests", async () => {
    const fetchMock = vi.fn();
    globalThis.fetch = fetchMock;

    const overlongKey = "k".repeat(MAX_IDEMPOTENCY_KEY_LENGTH + 1);
    await expect(
      apiClient("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify({ title: "Test" }),
        idempotencyKey: overlongKey,
        skipCsrf: true,
      })
    ).rejects.toMatchObject({
      status: 400,
      code: "invalid_idempotency_key",
    });

    await expect(
      apiClient("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify({ title: "Test" }),
        idempotencyKey: "   ",
        skipCsrf: true,
      })
    ).rejects.toMatchObject({
      status: 400,
      code: "invalid_idempotency_key",
    });

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("blocks non-same-origin absolute and protocol-relative URLs", async () => {
    const fetchMock = vi.fn();
    globalThis.fetch = fetchMock;

    expect(() => resolveSafeApiUrl("https://evil.example.com/api/v1/tickets", "")).toThrow(
      ApiError
    );
    expect(() => resolveSafeApiUrl("//evil.example.com/api/v1/tickets", "")).toThrow(
      ApiError
    );
    expect(() => resolveSafeApiUrl("javascript:alert(1)", "")).toThrow(ApiError);

    expect(
      resolveSafeApiUrl("https://api.goldtech.local/api/v1/tickets", "https://api.goldtech.local")
    ).toBe("https://api.goldtech.local/api/v1/tickets");

    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("sanitizes HTML, control characters, and Bearer tokens in error messages", () => {
    const err = new ApiError(500, {
      title: "<b>Server Error</b>",
      status: 500,
      code: "internal_error",
      detail: "Failure with Bearer secretToken12345\n<script>alert(1)</script>",
    });

    expect(err.message).not.toContain("secretToken12345");
    expect(err.message).not.toContain("<script>");
    expect(err.message).toContain("Bearer [redacted]");
    expect(formatApiError(err, "Fallback")).toBe(
      "[internal_error] Failure with Bearer [redacted] alert(1)"
    );
  });
});
