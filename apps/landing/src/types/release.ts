export type PlatformTarget = "windows-x64" | "android-arm64" | "android-universal";
export type PackageType = "msi" | "exe" | "apk";
export type SignatureStatus = "verified" | "self-signed" | "unsigned" | "not-applicable";

export interface ReleaseArtifact {
  platform: PlatformTarget;
  packageType: PackageType;
  version: string;
  minimumOs: string;
  buildSha: string;
  fileSize: number; // in bytes (0 when unbuilt)
  checksumSha256: string;
  signatureStatus: SignatureStatus;
  distributionUrl: string | null;
  publishedAt: string | null;
  isAvailable: boolean;
  notes?: string;
}

export interface ReleaseManifest {
  manifestVersion: string;
  repository: string;
  releases: ReleaseArtifact[];
  lastUpdated: string;
}
