import { ProblemDetails } from "./types";

export class ApiError extends Error {
  constructor(
    public status: number,
    public problem: ProblemDetails
  ) {
    super(problem.detail || problem.title || `HTTP ${status}`);
    this.name = "ApiError";
  }
}

export const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "https://localhost:7080";

/**
 * Extracts CSRF token from standard cookie patterns if present.
 */
function getCsrfToken(): string | null {
  if (typeof document === "undefined") return null;
  const match = document.cookie.match(/(?:^|;\s*)(?:XSRF-TOKEN|__RequestVerificationToken)=([^;]+)/);
  return match ? decodeURIComponent(match[1]) : null;
}

export interface RequestOptions extends RequestInit {
  timeoutMs?: number;
}

/**
 * Standard typed API client using HTTP-only cookies and CSRF headers.
 */
export async function apiClient<T>(endpoint: string, options: RequestOptions = {}): Promise<T> {
  const url = endpoint.startsWith("http") ? endpoint : `${API_BASE_URL}${endpoint}`;
  const timeoutMs = options.timeoutMs ?? 10000;

  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeoutMs);

  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");

  if (options.body && !(options.body instanceof FormData)) {
    headers.set("Content-Type", "application/json");
  }

  const method = (options.method || "GET").toUpperCase();
  const csrfToken = getCsrfToken();
  if (csrfToken && !["GET", "HEAD", "OPTIONS"].includes(method)) {
    headers.set("X-CSRF-TOKEN", csrfToken);
  }

  try {
    const response = await fetch(url, {
      ...options,
      headers,
      credentials: "include", // Required for HTTP-only session cookies
      signal: options.signal || controller.signal,
    });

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

    if (response.status === 204) {
      return {} as T;
    }

    return (await response.json()) as T;
  } finally {
    clearTimeout(timeoutId);
  }
}
