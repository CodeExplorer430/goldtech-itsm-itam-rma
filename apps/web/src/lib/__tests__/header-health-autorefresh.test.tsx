import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Header } from "../../components/layout/Header";
import { startAutoRefresh } from "../use-auto-refresh";

vi.mock("../auth-context", () => ({
  useAuth: () => ({
    session: {
      id: "00000000-0000-0000-0000-000000000001",
      username: "asset-admin@goldtech.example",
      roles: ["AssetAdmin"],
    },
    isLoading: false,
    login: vi.fn(),
    logout: vi.fn(),
    isSupervisor: false,
    isTechnician: false,
    isRequester: false,
    isAssetAdmin: true,
    isServiceStaff: false,
    isAuthenticated: true,
  }),
}));

afterEach(() => {
  vi.useRealTimers();
});

describe("Header API health probe & auto-refresh", () => {
  it("renders a clickable API status button showing Checking... before probe resolves", () => {
    const html = renderToStaticMarkup(<Header />);
    expect(html).toContain('aria-label="Re-check API status"');
    expect(html).toContain("Checking...");
    expect(html).not.toContain("Unreachable");
  });

  it("ticks while visible, pauses when hidden, refreshes on tab return, and cleans up", () => {
    vi.useFakeTimers();
    let visibility: DocumentVisibilityState = "visible";
    const listeners = new Set<() => void>();
    const fakeDoc = {
      get visibilityState() {
        return visibility;
      },
      addEventListener: (_type: string, fn: EventListenerOrEventListenerObject) => {
        if (typeof fn === "function") listeners.add(fn as () => void);
      },
      removeEventListener: (_type: string, fn: EventListenerOrEventListenerObject) => {
        if (typeof fn === "function") listeners.delete(fn as () => void);
      },
    } as unknown as Document;

    const refresh = vi.fn();
    const stop = startAutoRefresh(
      refresh,
      { intervalMs: 5000, minResumeGapMs: 5000 },
      {
        setInterval: (cb, ms) => setInterval(cb, ms),
        clearInterval: (id) => clearInterval(id as ReturnType<typeof setInterval>),
        now: () => Date.now(),
        document: fakeDoc,
      }
    );

    vi.advanceTimersByTime(5000);
    expect(refresh).toHaveBeenCalledTimes(1);

    // Pause while hidden
    visibility = "hidden";
    vi.advanceTimersByTime(15000);
    expect(refresh).toHaveBeenCalledTimes(1);

    // Returning to visible triggers an immediate catch-up refresh
    visibility = "visible";
    for (const fn of listeners) fn();
    expect(refresh).toHaveBeenCalledTimes(2);

    stop();
    vi.advanceTimersByTime(15000);
    expect(refresh).toHaveBeenCalledTimes(2);
    expect(listeners.size).toBe(0);
  });
});
