export type PlatformTarget = "windows-x64" | "android-arm64" | "android-universal";
export type PackageType = "zip" | "apk";
export type SignatureStatus =
  | "verified"
  | "test-signed"
  | "self-signed"
  | "unsigned"
  | "not-applicable";

export interface ReleaseArtifact {
  platform: PlatformTarget;
  packageType: PackageType;
  architecture?: string;
  version: string;
  minimumOs: string;
  buildSha: string;
  fileSize: number; // in bytes (0 when unbuilt)
  checksumSha256: string | null;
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
