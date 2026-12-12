import { ProblemDetails, CsrfResponse } from "./types";

export const MAX_IDEMPOTENCY_KEY_LENGTH = 128;

/**
 * Strips HTML tags, control characters, and potential secret-like tokens from error messages.
 */
export function sanitizeErrorText(value: string | undefined | null, maxLength = 300): string {
  if (!value) return "";
  const cleaned = value
    .replace(/<[^>]*>/g, " ")
    .replace(/[\u0000-\u001F\u007F]/g, " ")
    .replace(/Bearer\s+[A-Za-z0-9\-._~+/]+=*/gi, "Bearer [redacted]")
    .replace(/\s+/g, " ")
    .trim();
  if (cleaned.length <= maxLength) return cleaned;
  return `${cleaned.slice(0, maxLength - 3)}...`;
}

export class ApiError extends Error {
  public code?: string;
  public correlationId?: string;

  constructor(
    public status: number,
    public problem: ProblemDetails
  ) {
    const safeDetail = sanitizeErrorText(problem.detail);
    const safeTitle = sanitizeErrorText(problem.title);
    super(safeDetail || safeTitle || `HTTP ${status}`);
    this.name = "ApiError";
    this.code = problem.code ? sanitizeErrorText(problem.code, 80) : undefined;
    this.correlationId = problem.correlationId
      ? sanitizeErrorText(problem.correlationId, 80)
      : undefined;
    this.problem = {
      ...problem,
      title: safeTitle || `HTTP ${status}`,
      detail: safeDetail || undefined,
      code: this.code,
      correlationId: this.correlationId,
    };
  }
}

export function formatApiError(err: unknown, fallbackMessage: string): string {
  if (err instanceof ApiError) {
    const detail = err.problem.detail || err.problem.title;
    return err.code ? `[${err.code}] ${detail}` : detail;
  }
  return sanitizeErrorText(fallbackMessage);
}

export const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "";

/**
 * Resolves an API endpoint and rejects non-same-origin external URLs unless they
 * match the configured API_BASE_URL origin or current window origin.
 */
export function resolveSafeApiUrl(endpoint: string, baseUrl = API_BASE_URL): string {
  const trimmed = endpoint.trim();
  if (!trimmed || trimmed.startsWith("//")) {
    throw new ApiError(400, {
      title: "Invalid API Endpoint",
      status: 400,
      code: "external_url_blocked",
      detail: "Protocol-relative or empty API endpoints are not permitted.",
    });
  }

  if (trimmed.startsWith("/")) {
    const normalizedBase = baseUrl.endsWith("/") ? baseUrl.slice(0, -1) : baseUrl;
    return `${normalizedBase}${trimmed}`;
  }

  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    throw new ApiError(400, {
      title: "Invalid API Endpoint",
      status: 400,
      code: "external_url_blocked",
      detail: "API endpoint must be a relative path or valid same-origin HTTP(S) URL.",
    });
  }

  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
    throw new ApiError(400, {
      title: "Blocked External Request",
      status: 400,
      code: "external_url_blocked",
      detail: "Only HTTP(S) API requests are permitted.",
    });
  }

  if (parsed.username || parsed.password) {
    throw new ApiError(400, {
      title: "Blocked External Request",
      status: 400,
      code: "external_url_blocked",
      detail: "Credentials in API URLs are not permitted.",
    });
  }

  let allowedOrigin: string | null = null;
  if (baseUrl) {
    try {
      allowedOrigin = new URL(baseUrl).origin;
    } catch {
      allowedOrigin = null;
    }
  }
  if (!allowedOrigin && typeof window !== "undefined" && window.location?.origin && window.location.origin !== "null") {
    allowedOrigin = window.location.origin;
  }

  if (!allowedOrigin || parsed.origin !== allowedOrigin) {
    throw new ApiError(400, {
      title: "Blocked External Request",
      status: 400,
      code: "external_url_blocked",
      detail: "Refusing to send authenticated request to a non-same-origin URL.",
    });
  }

  return parsed.toString();
}

let cachedCsrfToken: string | null = null;
let isFetchingCsrf = false;
let csrfFetchPromise: Promise<string> | null = null;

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
  return () => {
    reachabilityListeners.delete(listener);
  };
}

export function getLastApiSuccessAt(): number | null {
  return lastApiSuccessAt;
}

export function resetApiReachabilityForTests(): void {
  lastApiSuccessAt = null;
  reachabilityListeners.clear();
}

let onUnauthorizedCallback: (() => void) | null = null;

export function setOnUnauthorizedCallback(cb: () => void) {
  onUnauthorizedCallback = cb;
}

/**
 * Fetches anti-forgery token from backend GET /api/v1/auth/csrf
 */
export async function fetchCsrfToken(): Promise<string> {
  if (cachedCsrfToken) return cachedCsrfToken;

  if (isFetchingCsrf && csrfFetchPromise) {
    return csrfFetchPromise;
  }

  isFetchingCsrf = true;
  csrfFetchPromise = (async () => {
    try {
      const csrfUrl = resolveSafeApiUrl("/api/v1/auth/csrf");
      const response = await fetch(csrfUrl, {
        method: "GET",
        headers: { Accept: "application/json" },
        credentials: "include",
      });

      if (response.status < 500) {
        markApiReachable();
      }

      if (!response.ok) {
        throw new Error(`Failed to fetch CSRF token: HTTP ${response.status}`);
      }

      const data = (await response.json()) as CsrfResponse;
      cachedCsrfToken = data.token;
      return data.token;
    } finally {
      isFetchingCsrf = false;
      csrfFetchPromise = null;
    }
  })();

  return csrfFetchPromise;
}

export function clearCachedCsrf() {
  cachedCsrfToken = null;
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

/**
 * Returns the existing pending key when retrying the exact same command/version/payload,
 * or allocates a fresh key if the command or payload changed.
 */
export function resolvePendingCommandKey(
  current: PendingCommandKeyState | null,
  fingerprint: string
): PendingCommandKeyState {
  if (current && current.fingerprint === fingerprint) {
    return current;
  }
  return { fingerprint, key: createIdempotencyKey() };
}

/**
 * Only definitive non-retryable 4xx responses (excluding 408/429) rotate the pending key.
 * Network outages, timeouts, 408, 429, and 5xx preserve the key for safe retry.
 */
export function shouldRotateCommandKey(err: unknown): boolean {
  if (!(err instanceof ApiError)) return false;
  return err.status >= 400 && err.status < 500 && err.status !== 408 && err.status !== 429;
}

export function isValidQrToken(token: string | null | undefined): token is string {
  return typeof token === "string" && /^[0-9a-fA-F]{64}$/.test(token);
}

export interface RequestOptions extends RequestInit {
  timeoutMs?: number;
  idempotencyKey?: string;
  version?: number;
  skipCsrf?: boolean;
}

export interface ApiResponse<T> {
  data: T;
  etag?: string | null;
  version?: number | null;
}

/**
 * Executes an authentic HTTP request against ASP.NET Core API with cookies,
 * CSRF protection, idempotency keys, and optimistic concurrency.
 */
export async function apiClient<T>(
  endpoint: string,
  options: RequestOptions = {}
): Promise<ApiResponse<T>> {
  const url = resolveSafeApiUrl(endpoint);
  const timeoutMs = options.timeoutMs ?? 10000;

  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");

  const method = (options.method || "GET").toUpperCase();
  const isMutating = ["POST", "PUT", "DELETE", "PATCH"].includes(method);

  if (options.body && !(options.body instanceof FormData)) {
    headers.set("Content-Type", "application/json");
  }

  // Attach bounded Idempotency-Key to mutating POST commands
  if (isMutating && method === "POST") {
    const key =
      options.idempotencyKey !== undefined
        ? validateIdempotencyKey(options.idempotencyKey)
        : createIdempotencyKey();
    headers.set("Idempotency-Key", key);
  }

  // Attach If-Match for optimistic concurrency
  if (options.version !== undefined && options.version !== null) {
    headers.set("If-Match", `"${options.version}"`);
  }

  // Attach CSRF token on mutating requests
  if (isMutating && !options.skipCsrf) {
    try {
      const csrf = await fetchCsrfToken();
      headers.set("X-CSRF-TOKEN", csrf);
    } catch {
      throw new ApiError(400, {
        title: "CSRF Token Required",
        status: 400,
        code: "csrf_token_missing",
        detail: "Failed to retrieve anti-forgery token before protected mutation.",
      });
    }
  }

  const {
    timeoutMs: optTimeoutMs,
    idempotencyKey: _idempotencyKey,
    version: _version,
    skipCsrf: _skipCsrf,
    signal: callerSignal,
    ...fetchOptions
  } = options;
  const effectiveTimeoutMs = optTimeoutMs ?? timeoutMs;

  const timeoutController = new AbortController();
  const timeoutId = setTimeout(() => timeoutController.abort(), effectiveTimeoutMs);

  let combinedSignal: AbortSignal = timeoutController.signal;
  let cleanupCallerSignal: (() => void) | null = null;

  if (callerSignal) {
    if (callerSignal.aborted) {
      timeoutController.abort(callerSignal.reason);
      combinedSignal = timeoutController.signal;
    } else if (typeof AbortSignal !== "undefined" && typeof AbortSignal.any === "function") {
      combinedSignal = AbortSignal.any([callerSignal, timeoutController.signal]);
    } else {
      const onCallerAbort = () => timeoutController.abort(callerSignal.reason);
      callerSignal.addEventListener("abort", onCallerAbort, { once: true });
      cleanupCallerSignal = () => callerSignal.removeEventListener("abort", onCallerAbort);
    }
  }

  try {
    const response = await fetch(url, {
      ...fetchOptions,
      headers,
      credentials: "include",
      signal: combinedSignal,
    });

    if (response.status < 500) {
      markApiReachable();
    }

    if (response.status === 401) {
      if (onUnauthorizedCallback) onUnauthorizedCallback();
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
      throw new ApiError(response.status, problem);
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
    if (cleanupCallerSignal) cleanupCallerSignal();
  }
}
