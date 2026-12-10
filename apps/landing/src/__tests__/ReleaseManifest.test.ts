import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  fetchReleaseManifest,
  getArtifact,
  isSafeDistributionUrl,
  DEFAULT_UNRELEASED_MANIFEST,
} from "../services/releaseManifest";
import { ReleaseManifest } from "../types/release";

const EMPTY_FILE_SHA256 =
  "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

describe("ReleaseManifest Service", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it("returns DEFAULT_UNRELEASED_MANIFEST if network fails", async () => {
    vi.spyOn(global, "fetch").mockRejectedValueOnce(new Error("Network Error"));

    const manifest = await fetchReleaseManifest();
    expect(manifest).toBeDefined();
    expect(manifest.manifestVersion).toBe("1.0.0");
    expect(manifest.releases.length).toBeGreaterThan(0);
    expect(manifest.releases.every((r) => !r.isAvailable)).toBe(true);
  });

  it("returns DEFAULT_UNRELEASED_MANIFEST if fetch returns 404", async () => {
    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: false,
      status: 404,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases.every((r) => !r.isAvailable)).toBe(true);
  });

  it("contains zero fake MSI/EXE entries and zero empty-file SHA-256 hashes in defaults and public manifest", () => {
    const publicManifestPath = path.resolve(
      process.cwd(),
      "public/manifests/releases.json"
    );
    const publicManifest = JSON.parse(
      readFileSync(publicManifestPath, "utf-8")
    ) as ReleaseManifest;

    for (const manifest of [DEFAULT_UNRELEASED_MANIFEST, publicManifest]) {
      expect(
        manifest.releases.some(
          (r) => (r.packageType as string) === "msi" || (r.packageType as string) === "exe"
        )
      ).toBe(false);
      expect(
        manifest.releases.some((r) => r.checksumSha256 === EMPTY_FILE_SHA256)
      ).toBe(false);
    }

    // Offline fallback manifest remains fail-closed
    expect(DEFAULT_UNRELEASED_MANIFEST.releases.every((r) => r.checksumSha256 === null)).toBe(true);
    expect(DEFAULT_UNRELEASED_MANIFEST.releases.every((r) => !r.isAvailable)).toBe(true);

    // Public staging manifest carries verified, truthfully labeled artifacts
    expect(publicManifest.releases).toHaveLength(2);
    const winZip = getArtifact(publicManifest, "windows-x64", "zip");
    expect(winZip?.isAvailable).toBe(true);
    expect(winZip?.signatureStatus).toBe("unsigned");
    expect(winZip?.checksumSha256).toMatch(/^[0-9a-f]{64}$/);
    expect(winZip?.buildSha).toMatch(/^[0-9a-f]{40}$/);
    expect(winZip?.fileSize).toBeGreaterThan(0);
    expect(isSafeDistributionUrl(winZip?.distributionUrl)).toBe(true);

    const apk = getArtifact(publicManifest, "android-arm64", "apk");
    expect(apk?.isAvailable).toBe(true);
    expect(apk?.signatureStatus).toBe("test-signed");
    expect(apk?.checksumSha256).toMatch(/^[0-9a-f]{64}$/);
    expect(apk?.buildSha).toMatch(/^[0-9a-f]{40}$/);
    expect(apk?.fileSize).toBeGreaterThan(0);
    expect(isSafeDistributionUrl(apk?.distributionUrl)).toBe(true);
  });

  it("finds valid zip and apk artifacts in default manifest", () => {
    const windowsZip = getArtifact(DEFAULT_UNRELEASED_MANIFEST, "windows-x64", "zip");
    expect(windowsZip).toBeDefined();
    expect(windowsZip?.packageType).toBe("zip");
    expect(windowsZip?.architecture).toBe("x64");
    expect(windowsZip?.signatureStatus).toBe("unsigned");
    expect(windowsZip?.checksumSha256).toBeNull();
    expect(windowsZip?.isAvailable).toBe(false);

    const androidApk = getArtifact(DEFAULT_UNRELEASED_MANIFEST, "android-arm64", "apk");
    expect(androidApk).toBeDefined();
    expect(androidApk?.packageType).toBe("apk");
    expect(androidApk?.architecture).toBe("arm64");
    expect(androidApk?.signatureStatus).toBe("test-signed");
    expect(androidApk?.checksumSha256).toBeNull();
    expect(androidApk?.isAvailable).toBe(false);
  });

  it("parses valid release manifest JSON with https distributionUrl", async () => {
    const mockData = {
      manifestVersion: "1.0.0",
      repository: "CodeExplorer430/goldtech-itsm-itam-rma",
      lastUpdated: "2026-11-05T00:00:00Z",
      releases: [
        {
          platform: "windows-x64",
          packageType: "zip",
          architecture: "x64",
          version: "1.0.0",
          minimumOs: "Windows 11 24H2 x64",
          buildSha: "abc12345",
          fileSize: 1048576,
          checksumSha256: "a".repeat(64),
          signatureStatus: "verified",
          distributionUrl: "https://downloads.goldtech.example/wpf-x64.zip",
          publishedAt: "2026-11-05T00:00:00Z",
          isAvailable: true,
        },
      ],
    };

    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => mockData,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases[0].isAvailable).toBe(true);
    expect(manifest.releases[0].packageType).toBe("zip");
    expect(manifest.releases[0].buildSha).toBe("abc12345");
    expect(manifest.releases[0].distributionUrl).toBe(
      "https://downloads.goldtech.example/wpf-x64.zip"
    );
  });

  it("fails closed on insecure http:// and non-https external distributionUrl values", async () => {
    expect(isSafeDistributionUrl("http://insecure.example.com/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("//protocol-relative.example.com/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("javascript:alert(1)")).toBe(false);
    expect(isSafeDistributionUrl("/downloads/goldtech-x64.zip")).toBe(true);
    expect(isSafeDistributionUrl("https://releases.goldtech.example/app.apk")).toBe(true);

    const insecureManifest = {
      manifestVersion: "1.0.0",
      repository: "CodeExplorer430/goldtech-itsm-itam-rma",
      lastUpdated: "2026-11-06T00:00:00Z",
      releases: [
        {
          platform: "windows-x64",
          packageType: "zip",
          architecture: "x64",
          version: "1.0.0",
          minimumOs: "Windows 11 24H2 x64",
          buildSha: "abc12345",
          fileSize: 1048576,
          checksumSha256: "b".repeat(64),
          signatureStatus: "verified",
          distributionUrl: "http://insecure.example.com/goldtech-x64.zip",
          publishedAt: "2026-11-06T00:00:00Z",
          isAvailable: true,
        },
      ],
    };

    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => insecureManifest,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases).toHaveLength(1);
    expect(manifest.releases[0].distributionUrl).toBeNull();
    expect(manifest.releases[0].isAvailable).toBe(false);
  });
});
