import {
  PackageType,
  PlatformTarget,
  ReleaseArtifact,
  ReleaseManifest,
  SignatureStatus,
} from "../types/release";

const VALID_PLATFORMS = new Set<PlatformTarget>([
  "windows-x64",
  "android-arm64",
  "android-universal",
]);
const VALID_PACKAGE_TYPES = new Set<PackageType>(["zip", "apk"]);
const VALID_SIGNATURE_STATUSES = new Set<SignatureStatus>([
  "verified",
  "test-signed",
  "self-signed",
  "unsigned",
  "not-applicable",
]);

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

/**
 * Accepts only same-origin relative paths (/...) or explicit HTTPS URLs.
 * Rejects http://, protocol-relative //, javascript:, data:, and malformed values.
 */
export function isSafeDistributionUrl(url: string | null | undefined): url is string {
  if (typeof url !== "string") return false;
  const trimmed = url.trim();
  if (!trimmed || trimmed !== url || trimmed.includes("\\")) return false;
  if (/[\u0000-\u001f\u007f\s]/.test(trimmed)) return false;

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
    return parsed.protocol === "https:" && parsed.hostname.length > 0;
  } catch {
    return false;
  }
}

function sanitizeArtifact(raw: unknown): ReleaseArtifact | null {
  if (!raw || typeof raw !== "object") return null;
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

  const rawUrl = typeof candidate.distributionUrl === "string" ? candidate.distributionUrl : null;
  const safeUrl = isSafeDistributionUrl(rawUrl) ? rawUrl : null;
  const isAvailable = Boolean(candidate.isAvailable && safeUrl);
  const fileSize =
    typeof candidate.fileSize === "number" &&
    Number.isFinite(candidate.fileSize) &&
    candidate.fileSize >= 0
      ? candidate.fileSize
      : 0;
  const checksumSha256 =
    typeof candidate.checksumSha256 === "string" && candidate.checksumSha256.trim().length > 0
      ? candidate.checksumSha256.trim()
      : null;

  return {
    platform: candidate.platform as PlatformTarget,
    packageType: candidate.packageType as PackageType,
    architecture:
      typeof candidate.architecture === "string" && candidate.architecture.trim().length > 0
        ? candidate.architecture.trim()
        : undefined,
    version: typeof candidate.version === "string" ? candidate.version : "unreleased",
    minimumOs: typeof candidate.minimumOs === "string" ? candidate.minimumOs : "Unspecified",
    buildSha: typeof candidate.buildSha === "string" ? candidate.buildSha : "unreleased",
    fileSize,
    checksumSha256,
    signatureStatus: candidate.signatureStatus as SignatureStatus,
    distributionUrl: safeUrl,
    publishedAt: typeof candidate.publishedAt === "string" ? candidate.publishedAt : null,
    isAvailable,
    notes: typeof candidate.notes === "string" ? candidate.notes : undefined,
  };
}

export async function fetchReleaseManifest(
  manifestUrl = "/manifests/releases.json"
): Promise<ReleaseManifest> {
  if (!isSafeDistributionUrl(manifestUrl)) {
    return DEFAULT_UNRELEASED_MANIFEST;
  }

  try {
    const res = await fetch(manifestUrl, {
      headers: { Accept: "application/json" },
    });
    if (!res.ok) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }
    const rawManifest = (await res.json()) as Partial<ReleaseManifest> | null;
    if (!rawManifest || !Array.isArray(rawManifest.releases)) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    const releases = rawManifest.releases
      .map(sanitizeArtifact)
      .filter((artifact): artifact is ReleaseArtifact => artifact !== null);

    if (releases.length === 0) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }

    return {
      manifestVersion:
        typeof rawManifest.manifestVersion === "string" ? rawManifest.manifestVersion : "1.0.0",
      repository:
        typeof rawManifest.repository === "string"
          ? rawManifest.repository
          : DEFAULT_UNRELEASED_MANIFEST.repository,
      lastUpdated:
        typeof rawManifest.lastUpdated === "string"
          ? rawManifest.lastUpdated
          : DEFAULT_UNRELEASED_MANIFEST.lastUpdated,
      releases,
    };
  } catch {
    return DEFAULT_UNRELEASED_MANIFEST;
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
