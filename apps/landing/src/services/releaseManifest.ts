import { ReleaseManifest, ReleaseArtifact } from "../types/release";

export const DEFAULT_UNRELEASED_MANIFEST: ReleaseManifest = {
  manifestVersion: "1.0.0",
  repository: "CodeExplorer430/goldtech-itsm-itam-rma",
  lastUpdated: new Date().toISOString(),
  releases: [
    {
      platform: "windows-x64",
      packageType: "exe",
      version: "1.0.0-pilot",
      minimumOs: "Windows 10 Build 19041+",
      buildSha: "unreleased",
      fileSize: 0,
      checksumSha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
      signatureStatus: "unsigned",
      distributionUrl: null,
      publishedAt: null,
      isAvailable: false,
      notes: "Release binary unavailable.",
    },
    {
      platform: "windows-x64",
      packageType: "msi",
      version: "1.0.0-pilot",
      minimumOs: "Windows 10 Build 19041+",
      buildSha: "unreleased",
      fileSize: 0,
      checksumSha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
      signatureStatus: "unsigned",
      distributionUrl: null,
      publishedAt: null,
      isAvailable: false,
      notes: "Release installer unavailable.",
    },
    {
      platform: "android-arm64",
      packageType: "apk",
      version: "1.0.0-pilot",
      minimumOs: "Android 8.0 (API 26)+",
      buildSha: "unreleased",
      fileSize: 0,
      checksumSha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
      signatureStatus: "unsigned",
      distributionUrl: null,
      publishedAt: null,
      isAvailable: false,
      notes: "Android APK unavailable.",
    },
  ],
};

export async function fetchReleaseManifest(): Promise<ReleaseManifest> {
  try {
    const res = await fetch("/manifests/releases.json", {
      headers: { Accept: "application/json" },
    });
    if (!res.ok) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }
    const manifest = (await res.json()) as ReleaseManifest;
    if (!manifest || !Array.isArray(manifest.releases)) {
      return DEFAULT_UNRELEASED_MANIFEST;
    }
    return manifest;
  } catch {
    return DEFAULT_UNRELEASED_MANIFEST;
  }
}

export function getArtifact(
  manifest: ReleaseManifest,
  platform: string,
  packageType: string
): ReleaseArtifact | undefined {
  return manifest.releases.find(
    (r) => r.platform === platform && r.packageType === packageType
  );
}
