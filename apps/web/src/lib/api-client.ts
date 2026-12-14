import { ProblemDetails, CsrfResponse } from "./types";
import {
  ApiError,
  isCsrfValidationFailure,
  parseRetryAfterSeconds,
  resolveSafeApiUrl,
} from "./api-safety";

export {
  API_BASE_URL,
  ApiError,
  UUID_REGEX,
  formatApiError,
  isCsrfValidationFailure,
  isValidQrToken,
  isValidUuid,
  parseRetryAfterSeconds,
  resolveSafeApiUrl,
  sanitizeErrorText,
} from "./api-safety";

export const MAX_IDEMPOTENCY_KEY_LENGTH = 128;
export const CSRF_FETCH_TIMEOUT_MS = 10_000;

let authSessionEpoch = 0;
let sessionAbortController = new AbortController();

let cachedCsrfToken: string | null = null;
let cachedCsrfEpoch: number | null = null;
let csrfFetchPromise: Promise<string> | null = null;
let csrfFetchEpoch: number | null = null;
let csrfFetchController: AbortController | null = null;

type ApiReachabilityListener = (timestamp: number) => void;
const reachabilityListeners = new Set<ApiReachabilityListener>();
let lastApiSuccessAt: number | null = null;

export function markApiReachable(timestamp = Date.now()): void {
  lastApiSuccessAt = timestamp;
  for (const listener of reachabilityListeners) {
    try {
      listener(timestamp);
    } catch {
      // Isolate listener errors so API responses never fail.
    }
  }
}

export function subscribeApiReachability(listener: ApiReachabilityListener): () => void {
  reachabilityListeners.add(listener);
  return () => { reachabilityListeners.delete(listener); };
}

export function getLastApiSuccessAt(): number | null { return lastApiSuccessAt; }
export function resetApiReachabilityForTests(): void { lastApiSuccessAt = null; reachabilityListeners.clear(); }
export function getAuthSessionEpoch(): number { return authSessionEpoch; }
export function getSessionAbortSignal(): AbortSignal { return sessionAbortController.signal; }

export function advanceAuthSessionEpoch(options?: { abortInFlight?: boolean }): number {
  authSessionEpoch += 1;
  clearCachedCsrf();
  if (options?.abortInFlight) {
    const previousController = sessionAbortController;
    sessionAbortController = new AbortController();
    previousController.abort(new DOMException("Auth session changed", "AbortError"));
  }
  return authSessionEpoch;
}

let onUnauthorizedCallback: (() => void) | null = null;
export function setOnUnauthorizedCallback(cb: (() => void) | null): void { onUnauthorizedCallback = cb; }
export function notifyUnauthorized(): void { onUnauthorizedCallback?.(); }

function createCombinedSignal(signals: Array<AbortSignal | undefined>): {
  signal: AbortSignal;
  cleanup: () => void;
} {
  const active = signals.filter((s): s is AbortSignal => Boolean(s));
  const fallbackController = new AbortController();

  for (const s of active) {
    if (s.aborted) {
      fallbackController.abort(s.reason);
      return { signal: fallbackController.signal, cleanup: () => {} };
    }
  }

  if (active.length === 1) {
    return { signal: active[0], cleanup: () => {} };
  }

  if (typeof AbortSignal !== "undefined" && typeof AbortSignal.any === "function") {
    return { signal: AbortSignal.any(active), cleanup: () => {} };
  }

  const cleanups: Array<() => void> = [];
  for (const s of active) {
    const onAbort = () => fallbackController.abort(s.reason);
    s.addEventListener("abort", onAbort, { once: true });
    cleanups.push(() => s.removeEventListener("abort", onAbort));
  }

  return {
    signal: fallbackController.signal,
    cleanup: () => {
      for (const fn of cleanups) fn();
    },
  };
}

function raceWithSignal<T>(promise: Promise<T>, signal?: AbortSignal): Promise<T> {
  if (!signal) return promise;
  if (signal.aborted) {
    return Promise.reject(
      signal.reason ?? new DOMException("The operation was aborted.", "AbortError")
    );
  }
  return new Promise<T>((resolve, reject) => {
    const onAbort = () => {
      reject(signal.reason ?? new DOMException("The operation was aborted.", "AbortError"));
    };
    signal.addEventListener("abort", onAbort, { once: true });
    promise.then(
      (value) => {
        signal.removeEventListener("abort", onAbort);
        resolve(value);
      },
      (err) => {
        signal.removeEventListener("abort", onAbort);
        reject(err);
      }
    );
  });
}

export interface FetchCsrfOptions {
  timeoutMs?: number;
  signal?: AbortSignal;
  skipUnauthorizedCallback?: boolean;
}

/** Fetches GET /api/v1/auth/csrf with timeout, single-flight reuse per epoch, and cleanup. */
export async function fetchCsrfToken(options: FetchCsrfOptions = {}): Promise<string> {
  if (options.signal?.aborted) {
    throw (
      options.signal.reason ??
      new DOMException("The operation was aborted.", "AbortError")
    );
  }

  const requestEpoch = authSessionEpoch;
  if (cachedCsrfToken !== null && cachedCsrfEpoch === requestEpoch) {
    return cachedCsrfToken;
  }

  if (csrfFetchPromise !== null && csrfFetchEpoch === requestEpoch) {
    return raceWithSignal(csrfFetchPromise, options.signal);
  }

  const timeoutMs = options.timeoutMs ?? CSRF_FETCH_TIMEOUT_MS;
  const controller = new AbortController();
  const timeoutId = setTimeout(() => {
    controller.abort(new DOMException("CSRF token request timed out", "TimeoutError"));
  }, timeoutMs);

  csrfFetchController = controller;
  csrfFetchEpoch = requestEpoch;

  let settled = false;
  let activePromise: Promise<string> | null = null;
  activePromise = (async () => {
    try {
      const csrfUrl = resolveSafeApiUrl("/api/v1/auth/csrf");
      const response = await fetch(csrfUrl, {
        method: "GET",
        headers: { Accept: "application/json" },
        credentials: "include",
        signal: controller.signal,
      });

      if (response.status < 500) {
        markApiReachable();
      }

      if (response.status === 401) {
        if (requestEpoch === authSessionEpoch) {
          clearCachedCsrf();
          if (!options.skipUnauthorizedCallback) {
            notifyUnauthorized();
          }
        }
        let detail = "Authentication is required to continue.";
        let code: string | undefined = "unauthorized";
        try {
          const parsed = (await response.json()) as Partial<ProblemDetails>;
          if (parsed.detail) detail = parsed.detail;
          if (parsed.code) code = parsed.code;
        } catch {
          // Use default unauthorized details when body is empty or non-JSON.
        }
        throw new ApiError(401, {
          title: response.statusText || "Unauthorized",
          status: 401,
          code,
          detail,
        });
      }

      if (!response.ok) {
        throw new Error(`Failed to fetch CSRF token: HTTP ${response.status}`);
      }

      const data = (await response.json()) as Partial<CsrfResponse>;
      if (typeof data?.token !== "string" || !data.token.trim()) {
        throw new Error("Invalid CSRF token payload");
      }

      if (requestEpoch !== authSessionEpoch) {
        throw new DOMException("CSRF token invalidated by session change", "AbortError");
      }

      cachedCsrfToken = data.token;
      cachedCsrfEpoch = requestEpoch;
      return data.token;
    } finally {
      settled = true;
      clearTimeout(timeoutId);
      if (csrfFetchPromise === activePromise) {
        csrfFetchPromise = null;
        csrfFetchEpoch = null;
        csrfFetchController = null;
      }
    }
  })();

  // Prevent unhandled rejection when callers abort early before activePromise settles.
  activePromise.catch(() => {});

  if (!settled) {
    csrfFetchPromise = activePromise;
  } else {
    csrfFetchEpoch = null;
    csrfFetchController = null;
  }

  return raceWithSignal(activePromise, options.signal);
}

export function clearCachedCsrf(): void {
  cachedCsrfToken = null;
  cachedCsrfEpoch = null;
  const controller = csrfFetchController;
  csrfFetchPromise = null;
  csrfFetchEpoch = null;
  csrfFetchController = null;
  if (controller && !controller.signal.aborted) {
    controller.abort(new DOMException("Cached CSRF cleared", "AbortError"));
  }
}

export function createIdempotencyKey(): string {
  const raw =
    typeof crypto !== "undefined" && crypto.randomUUID
      ? crypto.randomUUID()
      : `idemp_${Date.now()}_${Math.random().toString(36).substring(2, 11)}`;
  return raw.slice(0, MAX_IDEMPOTENCY_KEY_LENGTH);
}

export function validateIdempotencyKey(rawKey: string): string {
  const trimmed = rawKey.trim();
  if (!trimmed || trimmed.length > MAX_IDEMPOTENCY_KEY_LENGTH) {
    throw new ApiError(400, {
      title: "Invalid Idempotency-Key",
      status: 400,
      code: "invalid_idempotency_key",
      detail: `Idempotency-Key must be nonblank and at most ${MAX_IDEMPOTENCY_KEY_LENGTH} characters.`,
    });
  }
  return trimmed;
}

export interface PendingCommandKeyState {
  fingerprint: string;
  key: string;
}

export function buildCommandFingerprint(
  commandUrl: string,
  version: number | null | undefined,
  body: unknown = {}
): string {
  const serializedBody = typeof body === "string" ? body : JSON.stringify(body ?? {});
  return `${commandUrl}::${version ?? "none"}::${serializedBody}`;
}

export function resolvePendingCommandKey(
  current: PendingCommandKeyState | null,
  fingerprint: string
): PendingCommandKeyState {
  return current && current.fingerprint === fingerprint
    ? current
    : { fingerprint, key: createIdempotencyKey() };
}

export function shouldRotateCommandKey(err: unknown): boolean {
  if (!(err instanceof ApiError)) return false;
  return err.status >= 400 && err.status < 500 && err.status !== 408 && err.status !== 429;
}

export interface RequestOptions extends RequestInit {
  timeoutMs?: number;
  idempotencyKey?: string;
  version?: number;
  skipCsrf?: boolean;
  skipUnauthorizedCallback?: boolean;
}

export interface ApiResponse<T> {
  data: T;
  etag?: string | null;
  version?: number | null;
}

export async function apiClient<T>(
  endpoint: string,
  options: RequestOptions = {}
): Promise<ApiResponse<T>> {
  const url = resolveSafeApiUrl(endpoint);
  const timeoutMs = options.timeoutMs ?? 10000;
  const requestEpoch = authSessionEpoch;
  const sessionSignal = sessionAbortController.signal;

  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");

  const method = (options.method || "GET").toUpperCase();
  const isMutating = ["POST", "PUT", "DELETE", "PATCH"].includes(method);

  if (options.body && !(options.body instanceof FormData)) {
    headers.set("Content-Type", "application/json");
  }

  // Attach bounded Idempotency-Key once so any CSRF-refresh retry reuses the exact same key
  if (isMutating && method === "POST") {
    const key =
      options.idempotencyKey !== undefined
        ? validateIdempotencyKey(options.idempotencyKey)
        : createIdempotencyKey();
    headers.set("Idempotency-Key", key);
  }

  // Attach If-Match once so any CSRF-refresh retry preserves optimistic concurrency precondition
  if (options.version !== undefined && options.version !== null) {
    headers.set("If-Match", `"${options.version}"`);
  }

  const {
    timeoutMs: optTimeoutMs,
    idempotencyKey: _idempotencyKey,
    version: _version,
    skipCsrf,
    skipUnauthorizedCallback,
    signal: callerSignal,
    ...fetchOptions
  } = options;
  const effectiveTimeoutMs = optTimeoutMs ?? timeoutMs;
  const maxAttempts = isMutating && !skipCsrf ? 2 : 1;

  for (let attempt = 0; attempt < maxAttempts; attempt++) {
    const attemptHeaders = new Headers(headers);
    if (isMutating && !skipCsrf) {
      try {
        const csrf = await fetchCsrfToken({
          timeoutMs: Math.min(effectiveTimeoutMs, CSRF_FETCH_TIMEOUT_MS),
          signal: callerSignal ?? undefined,
          skipUnauthorizedCallback,
        });
        attemptHeaders.set("X-CSRF-TOKEN", csrf);
      } catch (err) {
        if (callerSignal?.aborted || sessionSignal.aborted) {
          throw err;
        }
        if (err instanceof ApiError && err.status === 401) {
          throw err;
        }
        throw new ApiError(400, {
          title: "CSRF Token Required",
          status: 400,
          code: "csrf_token_missing",
          detail: "Failed to retrieve anti-forgery token before protected mutation.",
        });
      }
    }

    const timeoutController = new AbortController();
    const timeoutId = setTimeout(() => timeoutController.abort(), effectiveTimeoutMs);
    const { signal: combinedSignal, cleanup } = createCombinedSignal([
      timeoutController.signal,
      callerSignal ?? undefined,
      sessionSignal,
    ]);

    try {
      const response = await fetch(url, {
        ...fetchOptions,
        headers: attemptHeaders,
        credentials: "include",
        signal: combinedSignal,
      });

      if (response.status < 500) {
        markApiReachable();
      }

      if (response.status === 401 && requestEpoch === authSessionEpoch) {
        clearCachedCsrf();
        if (!skipUnauthorizedCallback && onUnauthorizedCallback) {
          onUnauthorizedCallback();
        }
      }

      if (!response.ok) {
        let problem: ProblemDetails;
        try {
          const parsed = (await response.json()) as Partial<ProblemDetails>;
          problem = {
            type: parsed.type,
            title: parsed.title || response.statusText || "Server Error",
            status: typeof parsed.status === "number" ? parsed.status : response.status,
            detail: parsed.detail,
            instance: parsed.instance,
            code: parsed.code,
            correlationId: parsed.correlationId,
          };
        } catch {
          problem = {
            title: response.statusText || "Server Error",
            status: response.status,
            detail: `API request failed with HTTP ${response.status}`,
          };
        }

        if (
          attempt === 0 &&
          isMutating &&
          !skipCsrf &&
          requestEpoch === authSessionEpoch &&
          isCsrfValidationFailure(response.status, problem)
        ) {
          clearCachedCsrf();
          continue;
        }

        const retryAfterSeconds = parseRetryAfterSeconds(response.headers?.get?.("Retry-After") ?? null);
        throw new ApiError(response.status, problem, retryAfterSeconds);
      }

      const etag = response.headers.get("ETag");
      let version: number | null = null;
      if (etag) {
        const parsed = parseInt(etag.replace(/"/g, ""), 10);
        if (!isNaN(parsed)) version = parsed;
      }

      if (response.status === 204) {
        return { data: {} as T, etag, version };
      }

      const data = (await response.json()) as T;
      return { data, etag, version };
    } finally {
      clearTimeout(timeoutId);
      cleanup();
    }
  }

  throw new ApiError(400, {
    title: "CSRF Validation Failed",
    status: 400,
    code: "csrf_validation_failed",
    detail: "Anti-forgery validation failed after refreshing token.",
  });
}
