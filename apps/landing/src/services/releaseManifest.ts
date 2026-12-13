import {
  PackageType,
  PlatformTarget,
  ReleaseArtifact,
  ReleaseManifest,
  SignatureStatus,
} from "../types/release";
import { isLoopbackHostname } from "../lib/portalUrl";

const VALID_PLATFORMS = new Set<PlatformTarget>([
  "windows-x64",
  "android-arm64",
  "android-universal",
]);
const VALID_PACKAGE_TYPES = new Set<PackageType>(["zip", "apk"]);
const VALID_SIGNATURE_STATUSES = new Set<SignatureStatus>([
  "unsigned",
  "test-signed",
  "signed",
]);

export const APPROVED_DOWNLOAD_ORIGINS: readonly string[] = [
  "https://pub-a3e25b68ddfc4c75b30c079873cca8f0.r2.dev",
];

export const MANIFEST_FETCH_TIMEOUT_MS = 10_000;
export const MAX_ARTIFACT_FILE_SIZE_BYTES = 2 * 1024 * 1024 * 1024; // 2 GiB
const MAX_RELEASE_ENTRIES = 20;
const SHA256_HEX_RE = /^[0-9a-fA-F]{64}$/;
const CONTROL_OR_SPACE_RE = /[\u0000-\u001f\u007f\s]/;

export interface FetchReleaseManifestOptions {
  signal?: AbortSignal;
  timeoutMs?: number;
  approvedDownloadOrigins?: readonly string[];
}

export const DEFAULT_UNRELEASED_MANIFEST: ReleaseManifest = {
  manifestVersion: "1.0.0",
  repository: "CodeExplorer430/goldtech-itsm-itam-rma",
  lastUpdated: "2026-11-06T00:00:00Z",
  releases: [
    {
      platform: "windows-x64",
      packageType: "zip",
      architecture: "x64",
      version: "1.0.0-pilot",
      minimumOs: "Windows 11 24H2 x64",
      buildSha: "unreleased",
      fileSize: 0,
      checksumSha256: null,
      signatureStatus: "unsigned",
      distributionUrl: null,
      publishedAt: null,
      isAvailable: false,
      notes: "Unsigned portable Windows x64 ZIP package for internal technician evaluation.",
    },
    {
      platform: "android-arm64",
      packageType: "apk",
      architecture: "arm64",
      version: "1.0.0-pilot",
      minimumOs: "Android 7.0 (API 24)+",
      buildSha: "unreleased",
      fileSize: 0,
      checksumSha256: null,
      signatureStatus: "test-signed",
      distributionUrl: null,
      publishedAt: null,
      isAvailable: false,
      notes: "Test-signed Android arm64 APK evaluation companion for authorized field technicians.",
    },
  ],
};

function resolveApprovedDownloadOrigins(
  override?: readonly string[]
): Set<string> {
  const candidates = override ?? APPROVED_DOWNLOAD_ORIGINS;
  const origins = new Set<string>();
  for (const raw of candidates) {
    if (typeof raw !== "string") continue;
    const trimmed = raw.trim();
    if (!trimmed || trimmed.includes("\\") || CONTROL_OR_SPACE_RE.test(trimmed)) continue;
    try {
      const parsed = new URL(trimmed);
      if (
        parsed.protocol === "https:" &&
        parsed.hostname.length > 0 &&
        !parsed.username &&
        !parsed.password &&
        !isLoopbackHostname(parsed.hostname)
      ) {
        origins.add(parsed.origin);
      }
    } catch {
      // Ignore malformed origin entries.
    }
  }
  return origins;
}

/**
 * Accepts only same-origin relative paths (/...) or explicit HTTPS URLs on an approved origin.
 * Rejects http://, protocol-relative //, javascript:, data:, credentials, loopback, and unapproved hosts.
 */
export function isSafeDistributionUrl(
  url: string | null | undefined,
  approvedOrigins?: readonly string[]
): url is string {
  if (typeof url !== "string") return false;
  const trimmed = url.trim();
  if (!trimmed || trimmed !== url || trimmed.includes("\\")) return false;
  if (CONTROL_OR_SPACE_RE.test(trimmed)) return false;

  if (trimmed.startsWith("/")) {
    if (trimmed.startsWith("//")) return false;
    try {
      const parsed = new URL(trimmed, "https://localhost.invalid");
      return parsed.origin === "https://localhost.invalid" && parsed.pathname.startsWith("/");
    } catch {
      return false;
    }
  }

  try {
    const parsed = new URL(trimmed);
    if (
      parsed.protocol !== "https:" ||
      !parsed.hostname ||
      parsed.username ||
      parsed.password ||
      isLoopbackHostname(parsed.hostname)
    ) {
      return false;
    }
    const allowed = resolveApprovedDownloadOrigins(approvedOrigins);
    return allowed.has(parsed.origin);
  } catch {
    return false;
  }
}

export function isValidSha256Hex(checksum: unknown): checksum is string {
  return typeof checksum === "string" && SHA256_HEX_RE.test(checksum.trim()) && checksum.trim() === checksum;
}

function isValidBoundedPositiveFileSize(value: unknown): value is number {
  return (
    typeof value === "number" &&
    Number.isSafeInteger(value) &&
    value > 0 &&
    value <= MAX_ARTIFACT_FILE_SIZE_BYTES
  );
}

function sanitizeArtifact(
  raw: unknown,
  approvedDownloadOrigins?: readonly string[]
): ReleaseArtifact | null {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return null;
  const candidate = raw as Record<string, unknown>;

  if (
    typeof candidate.platform !== "string" ||
    !VALID_PLATFORMS.has(candidate.platform as PlatformTarget)
  ) {
    return null;
  }
  if (
    typeof candidate.packageType !== "string" ||
    !VALID_PACKAGE_TYPES.has(candidate.packageType as PackageType)
  ) {
    return null;
  }
  if (
    typeof candidate.signatureStatus !== "string" ||
    !VALID_SIGNATURE_STATUSES.has(candidate.signatureStatus as SignatureStatus)
  ) {
    return null;
  }
  if (typeof candidate.version !== "string" || candidate.version.trim().length === 0) {
    return null;
  }
  if (typeof candidate.minimumOs !== "string" || candidate.minimumOs.trim().length === 0) {
    return null;
  }
  if (typeof candidate.buildSha !== "string" || candidate.buildSha.trim().length === 0) {
    return null;
  }
  if (typeof candidate.isAvailable !== "boolean") {
    return null;
  }

  const rawUrl = typeof candidate.distributionUrl === "string" ? candidate.distributionUrl : null;
  const safeUrl = isSafeDistributionUrl(rawUrl, approvedDownloadOrigins) ? rawUrl : null;
  const checksumSha256 = isValidSha256Hex(candidate.checksumSha256)
    ? candidate.checksumSha256
    : null;
  const fileSize = isValidBoundedPositiveFileSize(candidate.fileSize) ? candidate.fileSize : 0;
  const validPositiveSize = fileSize > 0;

  // Fail closed: an available package requires an approved HTTPS URL, a 64-hex SHA-256, and positive bounded size.
  const isAvailable = Boolean(
    candidate.isAvailable && safeUrl && checksumSha256 && validPositiveSize
  );

  return {
    platform: candidate.platform as PlatformTarget,
    packageType: candidate.packageType as PackageType,
    architecture:
      typeof candidate.architecture === "string" && candidate.architecture.trim().length > 0
        ? candidate.architecture.trim()
        : undefined,
    version: candidate.version.trim(),
    minimumOs: candidate.minimumOs.trim(),
    buildSha: candidate.buildSha.trim(),
    fileSize: isAvailable ? fileSize : 0,
    checksumSha256,
    signatureStatus: candidate.signatureStatus as SignatureStatus,
    distributionUrl: isAvailable ? safeUrl : null,
    publishedAt: typeof candidate.publishedAt === "string" ? candidate.publishedAt : null,
    isAvailable,
    notes: typeof candidate.notes === "string" ? candidate.notes : undefined,
  };
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === "string" && value.trim().length > 0;
}

export async function fetchReleaseManifest(
  manifestUrl = "/manifests/releases.json",
  options: FetchReleaseManifestOptions = {}
): Promise<ReleaseManifest> {
  const {
    signal: callerSignal,
    timeoutMs = MANIFEST_FETCH_TIMEOUT_MS,
    approvedDownloadOrigins,
  } = options;

  if (!isSafeDistributionUrl(manifestUrl, approvedDownloadOrigins)) {
    return DEFAULT_UNRELEASED_MANIFEST;
  }
  if (callerSignal?.aborted) {
    return DEFAULT_UNRELEASED_MANIFEST;
  }

  const controller = new AbortController();
  const onCallerAbort = () => controller.abort();
  callerSignal?.addEventListener("abort", onCallerAbort, { once: true });

  const boundedTimeoutMs =
    typeof timeoutMs === "number" && Number.isFinite(timeoutMs) && timeoutMs > 0
      ? timeoutMs
      : MANIFEST_FETCH_TIMEOUT_MS;
  const timeoutHandle = setTimeout(() => controller.abort(), boundedTimeoutMs);

  try {
    const res = await fetch(manifestUrl, {
      headers: { Accept: "application/json" },
      signal: controller.signal,
    });
    if (!res.ok) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    const rawManifest: unknown = await res.json();
    if (!rawManifest || typeof rawManifest !== "object" || Array.isArray(rawManifest)) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    const record = rawManifest as Record<string, unknown>;
    if (
      !isNonEmptyString(record.manifestVersion) ||
      !isNonEmptyString(record.repository) ||
      !isNonEmptyString(record.lastUpdated) ||
      !Array.isArray(record.releases) ||
      record.releases.length === 0 ||
      record.releases.length > MAX_RELEASE_ENTRIES
    ) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    const releases = record.releases
      .map((entry) => sanitizeArtifact(entry, approvedDownloadOrigins))
      .filter((artifact): artifact is ReleaseArtifact => artifact !== null);

    if (releases.length === 0) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    return {
      manifestVersion: record.manifestVersion.trim(),
      repository: record.repository.trim(),
      lastUpdated: record.lastUpdated.trim(),
      releases,
    };
  } catch {
    return DEFAULT_UNRELEASED_MANIFEST;
  } finally {
    clearTimeout(timeoutHandle);
    callerSignal?.removeEventListener("abort", onCallerAbort);
  }
}

export function getArtifact(
  manifest: ReleaseManifest,
  platform: PlatformTarget | string,
  packageType: PackageType | string
): ReleaseArtifact | undefined {
  return manifest.releases.find(
    (r) => r.platform === platform && r.packageType === packageType
  );
}
