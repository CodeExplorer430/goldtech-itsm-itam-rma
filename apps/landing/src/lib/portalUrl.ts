export const APPROVED_PORTAL_ORIGINS: readonly string[] = [
  "https://goldtech-service-portal.onrender.com",
];

const CONTROL_OR_SPACE_RE = /[\u0000-\u001f\u007f\s]/;

export interface ResolvePortalUrlOptions {
  isDev?: boolean;
  approvedOriginsRaw?: string;
  devFallback?: string;
}

export function isLoopbackHostname(hostname: string): boolean {
  const normalized = hostname.trim().toLowerCase().replace(/^\[|\]$/g, "");
  return (
    normalized === "localhost" ||
    normalized.endsWith(".localhost") ||
    normalized === "::" ||
    normalized === "::1" ||
    normalized === "0:0:0:0:0:0:0:0" ||
    normalized === "0:0:0:0:0:0:0:1" ||
    normalized === "0.0.0.0" ||
    normalized === "127.0.0.1" ||
    /^127(?:\.\d{1,3}){3}$/.test(normalized) ||
    normalized === "::ffff:0:0" ||
    normalized === "::ffff:0.0.0.0" ||
    /^::ffff:7f[0-9a-f]{2}:[0-9a-f]{1,4}$/.test(normalized) ||
    /^::ffff:127(?:\.\d{1,3}){3}$/.test(normalized)
  );
}

function parseBareHttpsOrigin(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed || trimmed.includes("\\") || CONTROL_OR_SPACE_RE.test(trimmed)) {
    return null;
  }
  try {
    const parsed = new URL(trimmed);
    if (
      parsed.protocol !== "https:" ||
      !parsed.hostname ||
      parsed.username ||
      parsed.password ||
      isLoopbackHostname(parsed.hostname) ||
      (parsed.pathname !== "/" && parsed.pathname !== "") ||
      parsed.search ||
      parsed.hash
    ) {
      return null;
    }
    return parsed.origin;
  } catch {
    return null;
  }
}

export function parseApprovedPortalOrigins(extraRaw?: string): Set<string> {
  const origins = new Set<string>(APPROVED_PORTAL_ORIGINS);
  if (!extraRaw) {
    return origins;
  }
  for (const entry of extraRaw.split(/[,;]/)) {
    const parsed = parseBareHttpsOrigin(entry);
    if (parsed) {
      origins.add(parsed);
    }
  }
  return origins;
}

export function resolvePortalUrl(
  rawUrl: string | undefined | null,
  options: ResolvePortalUrlOptions = {}
): string {
  const { isDev = false, approvedOriginsRaw, devFallback } = options;
  const trimmed = typeof rawUrl === "string" ? rawUrl.trim() : "";

  if (!trimmed) {
    if (isDev && devFallback) {
      return resolvePortalUrl(devFallback, { isDev: true, approvedOriginsRaw });
    }
    throw new Error(
      "VITE_PORTAL_URL must be configured to an approved HTTPS origin for non-dev builds."
    );
  }

  if (trimmed.includes("\\") || CONTROL_OR_SPACE_RE.test(trimmed)) {
    throw new Error("VITE_PORTAL_URL contains invalid characters.");
  }

  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    throw new Error("VITE_PORTAL_URL must be a valid HTTPS URL.");
  }

  if (parsed.protocol !== "https:") {
    throw new Error("VITE_PORTAL_URL must use the https:// scheme.");
  }
  if (!parsed.hostname || parsed.username || parsed.password) {
    throw new Error("VITE_PORTAL_URL must not contain embedded credentials.");
  }
  if (parsed.search || parsed.hash) {
    throw new Error("VITE_PORTAL_URL must not include query parameters or fragments.");
  }

  const loopback = isLoopbackHostname(parsed.hostname);
  if (loopback) {
    if (!isDev) {
      throw new Error(
        "VITE_PORTAL_URL must not target localhost or loopback addresses outside dev mode."
      );
    }
    return parsed.pathname === "/" ? parsed.origin : `${parsed.origin}${parsed.pathname}`;
  }

  const approvedOrigins = parseApprovedPortalOrigins(approvedOriginsRaw);
  if (!approvedOrigins.has(parsed.origin)) {
    throw new Error(
      `VITE_PORTAL_URL origin "${parsed.origin}" is not in the approved portal origins allowlist.`
    );
  }

  return parsed.pathname === "/" ? parsed.origin : `${parsed.origin}${parsed.pathname}`;
}

export function tryResolvePortalUrl(
  rawUrl: string | undefined | null,
  options: ResolvePortalUrlOptions = {}
): string | null {
  try {
    return resolvePortalUrl(rawUrl, options);
  } catch {
    return null;
  }
}
