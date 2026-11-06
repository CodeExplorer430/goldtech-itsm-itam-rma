import { ProblemDetails, CsrfResponse } from "./types";

export class ApiError extends Error {
  public code?: string;
  public correlationId?: string;

  constructor(
    public status: number,
    public problem: ProblemDetails
  ) {
    super(problem.detail || problem.title || `HTTP ${status}`);
    this.name = "ApiError";
    this.code = problem.code;
    this.correlationId = problem.correlationId;
  }
}

export const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "";

let cachedCsrfToken: string | null = null;
let isFetchingCsrf = false;
let csrfFetchPromise: Promise<string> | null = null;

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
      const response = await fetch(`${API_BASE_URL}/api/v1/auth/csrf`, {
        method: "GET",
        headers: { Accept: "application/json" },
        credentials: "include",
      });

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
  return typeof crypto !== "undefined" && crypto.randomUUID
    ? crypto.randomUUID()
    : `idemp_${Date.now()}_${Math.random().toString(36).substring(2, 9)}`;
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
  const url = endpoint.startsWith("http") ? endpoint : `${API_BASE_URL}${endpoint}`;
  const timeoutMs = options.timeoutMs ?? 10000;

  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeoutMs);

  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");

  const method = (options.method || "GET").toUpperCase();
  const isMutating = ["POST", "PUT", "DELETE", "PATCH"].includes(method);

  if (options.body && !(options.body instanceof FormData)) {
    headers.set("Content-Type", "application/json");
  }

  // Attach Idempotency-Key to mutating POST commands
  if (isMutating && method === "POST") {
    const key = options.idempotencyKey || (typeof crypto !== "undefined" && crypto.randomUUID ? crypto.randomUUID() : `idemp_${Date.now()}`);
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
      clearTimeout(timeoutId);
      throw new ApiError(400, {
        title: "CSRF Token Required",
        status: 400,
        code: "csrf_token_missing",
        detail: "Failed to retrieve anti-forgery token before protected mutation.",
      });
    }
  }

  try {
    const response = await fetch(url, {
      ...options,
      headers,
      credentials: "include", // Requires same-origin or reverse-proxied cookie handling
      signal: options.signal || controller.signal,
    });

    if (response.status === 401) {
      if (onUnauthorizedCallback) onUnauthorizedCallback();
    }

    if (!response.ok) {
      let problem: ProblemDetails;
      try {
        problem = await response.json();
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
  }
}
