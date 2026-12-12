import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { checkApiHealth } from "../api";
import {
  apiClient,
  getLastApiSuccessAt,
  markApiReachable,
  resetApiReachabilityForTests,
  subscribeApiReachability,
} from "../api-client";
import {
  applyHealthProbeFailure,
  applyHealthProbeSuccess,
  applyLiveTrafficSuccess,
  createInitialHealthState,
  Header,
  RECENT_TRAFFIC_GRACE_MS,
} from "../../components/layout/Header";

vi.mock("../auth-context", () => ({
  useAuth: () => ({
    session: {
      id: "00000000-0000-0000-0000-000000000001",
      username: "sarah.supervisor",
      roles: ["Supervisor"],
    },
    isLoading: false,
    login: vi.fn(),
    logout: vi.fn(),
    isSupervisor: true,
    isTechnician: false,
    isRequester: false,
    isAssetAdmin: false,
    isServiceStaff: false,
    isAuthenticated: true,
  }),
}));

const originalFetch = globalThis.fetch;

beforeEach(() => {
  resetApiReachabilityForTests();
});

afterEach(() => {
  globalThis.fetch = originalFetch;
  resetApiReachabilityForTests();
  vi.restoreAllMocks();
});

describe("API health & reachability resilience", () => {
  it("checkApiHealth sends credentials include and retries once after a transient network error", async () => {
    const fetchMock = vi
      .fn<typeof fetch>()
      .mockRejectedValueOnce(new TypeError("Failed to fetch"))
      .mockResolvedValueOnce(
        new Response(JSON.stringify({ service: "api", status: "up", phase: "live" }), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        })
      );
    globalThis.fetch = fetchMock;

    const result = await checkApiHealth({ retries: 1, retryDelayMs: 0, timeoutMs: 2000 });

    expect(result).toEqual({ service: "api", status: "up", phase: "live" });
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const firstInit = fetchMock.mock.calls[0]?.[1];
    expect(firstInit?.credentials).toBe("include");
    expect(firstInit?.cache).toBe("no-store");
    expect(firstInit?.signal).toBeInstanceOf(AbortSignal);
  });

  it("apiClient reachability signal notifies subscribers on HTTP responses below 500 and ignores 503 gateway errors", async () => {
    const timestamps: number[] = [];
    const unsubscribe = subscribeApiReachability((ts) => timestamps.push(ts));

    globalThis.fetch = vi.fn<typeof fetch>().mockResolvedValueOnce(
      new Response(JSON.stringify({ title: "Service Unavailable", status: 503 }), {
        status: 503,
        headers: { "Content-Type": "application/json" },
      })
    );

    await expect(apiClient("/api/v1/auth/me")).rejects.toThrow();
    expect(timestamps).toHaveLength(0);
    expect(getLastApiSuccessAt()).toBeNull();

    globalThis.fetch = vi.fn<typeof fetch>().mockResolvedValueOnce(
      new Response(JSON.stringify({ id: "u-1" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
    );

    await apiClient("/api/v1/auth/me");
    expect(timestamps).toHaveLength(1);
    expect(getLastApiSuccessAt()).toBe(timestamps[0]);

    globalThis.fetch = vi.fn<typeof fetch>().mockResolvedValueOnce(
      new Response(JSON.stringify({ title: "Forbidden", status: 403 }), {
        status: 403,
        headers: { "Content-Type": "application/json" },
      })
    );

    await expect(apiClient("/api/v1/admin-only")).rejects.toThrow();
    expect(timestamps).toHaveLength(2);

    unsubscribe();
  });

  it("Header shows Online immediately when live API traffic succeeds and requires two consecutive failures before showing Unreachable", () => {
    const t0 = 1_700_000_000_000;

    // 1. Live API traffic marks reachability -> Header immediately renders Online
    markApiReachable(t0);
    const initialFromLiveTraffic = createInitialHealthState(getLastApiSuccessAt(), t0 + 500);
    const onlineHtml = renderToStaticMarkup(
      <Header initialHealthState={initialFromLiveTraffic} />
    );
    expect(onlineHtml).toContain("Online");
    expect(onlineHtml).toContain("md:flex");
    expect(onlineHtml).not.toContain("Unreachable");

    // 2. Starting fresh without prior traffic -> Checking... until 2 consecutive failures
    let state = createInitialHealthState(null, t0);
    expect(renderToStaticMarkup(<Header initialHealthState={state} />)).toContain("Checking...");

    state = applyHealthProbeFailure(state, t0 + 1_000);
    const afterFirstFailureHtml = renderToStaticMarkup(<Header initialHealthState={state} />);
    expect(afterFirstFailureHtml).toContain("Checking...");
    expect(afterFirstFailureHtml).not.toContain("Unreachable");

    state = applyHealthProbeFailure(state, t0 + 16_000);
    const afterSecondFailureHtml = renderToStaticMarkup(<Header initialHealthState={state} />);
    expect(afterSecondFailureHtml).toContain("Unreachable");

    // 3. Live traffic recovery resets failure count and restores Online immediately
    state = applyLiveTrafficSuccess(state, t0 + 20_000);
    expect(state.failureCount).toBe(0);
    expect(renderToStaticMarkup(<Header initialHealthState={state} />)).toContain("Online");

    // 4. Probe failure within 45s grace window keeps Online even after two failures,
    //    and only clears to Unreachable once traffic is stale (> 45s) and failures >= 2
    state = applyHealthProbeSuccess(state, { service: "api", status: "up", phase: "live" }, t0 + 30_000);
    expect(renderToStaticMarkup(<Header initialHealthState={state} />)).toContain("Online");

    state = applyHealthProbeFailure(state, t0 + 40_000);
    state = applyHealthProbeFailure(state, t0 + 55_000);
    expect(renderToStaticMarkup(<Header initialHealthState={state} />)).toContain("Online");

    state = applyHealthProbeFailure(state, t0 + 30_000 + RECENT_TRAFFIC_GRACE_MS + 1_000);
    expect(renderToStaticMarkup(<Header initialHealthState={state} />)).toContain("Unreachable");
  });
});
