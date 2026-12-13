import { ProblemDetails } from "./types";

export const UUID_REGEX =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "";

const CONTROL_CHAR_REGEX = /[\u0000-\u001F\u007F]/;
const ENCODED_SLASH_OR_BACKSLASH_REGEX = /%(?:2f|5c)/i;
const SENTINEL_ORIGIN = "https://goldtech.invalid";
const ALLOWED_PATH_PREFIXES = ["/api/", "/health/"] as const;

export function isValidUuid(value: string | undefined | null): value is string {
  return typeof value === "string" && UUID_REGEX.test(value.trim());
}

export function isValidQrToken(token: string | null | undefined): token is string {
  return typeof token === "string" && /^[0-9a-fA-F]{64}$/.test(token);
}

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

export function parseRetryAfterSeconds(headerValue: string | null): number | undefined {
  if (!headerValue) return undefined;
  const trimmed = headerValue.trim();
  if (/^\d+$/.test(trimmed)) {
    const parsed = Number.parseInt(trimmed, 10);
    if (Number.isFinite(parsed) && parsed > 0) return Math.min(parsed, 3600);
  }
  const dateMs = Date.parse(trimmed);
  if (!Number.isNaN(dateMs)) {
    const deltaSeconds = Math.ceil((dateMs - Date.now()) / 1000);
    if (deltaSeconds > 0) return Math.min(deltaSeconds, 3600);
  }
  return undefined;
}

export class ApiError extends Error {
  public code?: string;
  public correlationId?: string;
  public retryAfterSeconds?: number;

  constructor(
    public status: number,
    public problem: ProblemDetails,
    retryAfterSeconds?: number
  ) {
    const safeDetail = sanitizeErrorText(problem.detail);
    const safeTitle = sanitizeErrorText(problem.title);
    super(safeDetail || safeTitle || `HTTP ${status}`);
    this.name = "ApiError";
    this.code = problem.code ? sanitizeErrorText(problem.code, 80) : undefined;
    this.correlationId = problem.correlationId
      ? sanitizeErrorText(problem.correlationId, 80)
      : undefined;
    this.retryAfterSeconds = retryAfterSeconds;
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

export function isCsrfValidationFailure(status: number, problem: ProblemDetails): boolean {
  if (status !== 400) return false;
  const code = problem.code?.trim().toLowerCase();
  const title = problem.title?.trim().toLowerCase();
  return code === "csrf_validation_failed" || title === "csrf_validation_failed";
}

function blockedUrlError(title: string, detail: string): ApiError {
  return new ApiError(400, {
    title,
    status: 400,
    code: "external_url_blocked",
    detail,
  });
}

function validateRawPathSegments(rawPath: string): void {
  if (ENCODED_SLASH_OR_BACKSLASH_REGEX.test(rawPath)) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Encoded slash or backslash path traversal sequences are not permitted."
    );
  }
  if (rawPath.includes("//")) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Duplicate slash segments in API paths are not permitted."
    );
  }

  for (const segment of rawPath.split("/")) {
    if (segment === "." || segment === "..") {
      throw blockedUrlError(
        "Invalid API Endpoint",
        "Dot path traversal segments are not permitted."
      );
    }
    let decoded: string;
    try {
      decoded = decodeURIComponent(segment);
    } catch {
      throw blockedUrlError(
        "Invalid API Endpoint",
        "Malformed percent-encoding in API path."
      );
    }
    if (
      decoded === "." ||
      decoded === ".." ||
      decoded.includes("/") ||
      decoded.includes("\\") ||
      CONTROL_CHAR_REGEX.test(decoded)
    ) {
      throw blockedUrlError(
        "Invalid API Endpoint",
        "Encoded dot or separator path traversal sequences are not permitted."
      );
    }
  }
}

function assertAllowedApiPath(pathname: string, basePrefix: string): void {
  let relativePath = pathname;
  if (basePrefix) {
    if (!pathname.startsWith(`${basePrefix}/`)) {
      throw blockedUrlError(
        "Blocked API Path",
        "API endpoint pathname must remain within the configured API base path."
      );
    }
    relativePath = pathname.slice(basePrefix.length);
  }
  const isAllowed = ALLOWED_PATH_PREFIXES.some((prefix) =>
    relativePath.startsWith(prefix)
  );
  if (!isAllowed) {
    throw blockedUrlError(
      "Blocked API Path",
      "API endpoint pathname must stay within approved /api/ or /health/ boundaries."
    );
  }
}

/**
 * Resolves an API endpoint, rejecting backslashes, control chars, credentials,
 * encoded slash/backslash or dot-segment traversal, protocol-relative URLs,
 * unexpected schemes, cross-origin URLs, and paths outside /api/ or /health/.
 */
export function resolveSafeApiUrl(endpoint: string, baseUrl = API_BASE_URL): string {
  const trimmed = endpoint.trim();
  if (!trimmed) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Empty API endpoints are not permitted."
    );
  }

  if (CONTROL_CHAR_REGEX.test(trimmed)) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Control characters in API endpoints are not permitted."
    );
  }

  if (trimmed.includes("\\")) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Backslashes in API endpoints are not permitted."
    );
  }

  if (trimmed.startsWith("//")) {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "Protocol-relative API endpoints are not permitted."
    );
  }

  const trimmedBase = baseUrl.trim();
  let allowedOrigin: string | null = null;
  let basePrefix = "";

  if (trimmedBase) {
    if (CONTROL_CHAR_REGEX.test(trimmedBase) || trimmedBase.includes("\\")) {
      throw blockedUrlError(
        "Invalid API Base URL",
        "Configured API base URL contains disallowed characters."
      );
    }
    let parsedBase: URL;
    try {
      parsedBase = new URL(trimmedBase);
    } catch {
      throw blockedUrlError(
        "Invalid API Base URL",
        "Configured API base URL must be a valid HTTP(S) URL."
      );
    }
    if (
      (parsedBase.protocol !== "http:" && parsedBase.protocol !== "https:") ||
      parsedBase.username ||
      parsedBase.password
    ) {
      throw blockedUrlError(
        "Invalid API Base URL",
        "Configured API base URL must use HTTP(S) without embedded credentials."
      );
    }
    allowedOrigin = parsedBase.origin;
    basePrefix = parsedBase.pathname.replace(/\/+$/, "");
  } else if (
    typeof window !== "undefined" &&
    window.location?.origin &&
    window.location.origin !== "null"
  ) {
    allowedOrigin = window.location.origin;
  }

  if (trimmed.startsWith("/")) {
    const rawPath = trimmed.split(/[?#]/, 1)[0];
    validateRawPathSegments(rawPath);

    const parseOrigin = allowedOrigin ?? SENTINEL_ORIGIN;
    let resolved: URL;
    try {
      resolved = new URL(`${basePrefix}${trimmed}`, parseOrigin);
    } catch {
      throw blockedUrlError(
        "Invalid API Endpoint",
        "API endpoint could not be resolved against the allowed origin."
      );
    }

    if (resolved.origin !== parseOrigin || resolved.username || resolved.password) {
      throw blockedUrlError(
        "Blocked External Request",
        "Relative API endpoint escaped the allowed origin."
      );
    }

    assertAllowedApiPath(resolved.pathname, basePrefix);
    return trimmedBase ? resolved.toString() : `${resolved.pathname}${resolved.search}`;
  }

  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    throw blockedUrlError(
      "Invalid API Endpoint",
      "API endpoint must be a relative path or valid same-origin HTTP(S) URL."
    );
  }

  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
    throw blockedUrlError(
      "Blocked External Request",
      "Only HTTP(S) API requests are permitted."
    );
  }

  if (parsed.username || parsed.password) {
    throw blockedUrlError(
      "Blocked External Request",
      "Credentials in API URLs are not permitted."
    );
  }

  if (!allowedOrigin || parsed.origin !== allowedOrigin) {
    throw blockedUrlError(
      "Blocked External Request",
      "Refusing to send authenticated request to a non-same-origin URL."
    );
  }

  const schemeSep = trimmed.indexOf("://");
  const afterScheme = schemeSep >= 0 ? trimmed.slice(schemeSep + 3) : trimmed;
  const slashIdx = afterScheme.indexOf("/");
  const rawPath = slashIdx >= 0 ? afterScheme.slice(slashIdx).split(/[?#]/, 1)[0] : "/";
  validateRawPathSegments(rawPath);
  assertAllowedApiPath(parsed.pathname, basePrefix);

  return parsed.toString();
}
