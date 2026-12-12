import { useEffect, useRef } from "react";

export interface AutoRefreshOptions {
  intervalMs: number;
  enabled?: boolean;
  refreshOnVisible?: boolean;
  minResumeGapMs?: number;
}

export interface AutoRefreshHost {
  setInterval: (cb: () => void, ms: number) => unknown;
  clearInterval: (id: unknown) => void;
  now?: () => number;
  document?: Pick<Document, "visibilityState" | "addEventListener" | "removeEventListener">;
}

/**
 * Starts a visibility-aware auto-refresh loop and returns its cleanup disposer.
 */
export function startAutoRefresh(
  onRefresh: () => void | Promise<void>,
  {
    intervalMs,
    enabled = true,
    refreshOnVisible = true,
    minResumeGapMs = 5000,
  }: AutoRefreshOptions,
  host: AutoRefreshHost = {
    setInterval: (cb, ms) => window.setInterval(cb, ms),
    clearInterval: (id) => window.clearInterval(id as number),
    now: () => Date.now(),
    document: typeof document !== "undefined" ? document : undefined,
  }
): () => void {
  if (!enabled || intervalMs <= 0) return () => {};
  const now = host.now ?? (() => Date.now());
  const doc = host.document;
  let lastRun = now();

  const trigger = () => {
    if (doc && doc.visibilityState === "hidden") return;
    lastRun = now();
    void onRefresh();
  };

  const timer = host.setInterval(trigger, intervalMs);

  const handleVisibilityChange = () => {
    if (!refreshOnVisible || !doc) return;
    if (doc.visibilityState === "visible" && now() - lastRun >= minResumeGapMs) {
      trigger();
    }
  };

  doc?.addEventListener("visibilitychange", handleVisibilityChange);

  return () => {
    host.clearInterval(timer);
    doc?.removeEventListener("visibilitychange", handleVisibilityChange);
  };
}

/**
 * Periodically invokes `onRefresh` while the browser tab is visible,
 * and optionally triggers a refresh when returning to the tab.
 */
export function useAutoRefresh(
  onRefresh: () => void | Promise<void>,
  options: AutoRefreshOptions
): void {
  const callbackRef = useRef(onRefresh);

  useEffect(() => {
    callbackRef.current = onRefresh;
  }, [onRefresh]);

  useEffect(() => {
    return startAutoRefresh(() => callbackRef.current(), options);
  }, [options.enabled, options.intervalMs, options.refreshOnVisible, options.minResumeGapMs]);
}
