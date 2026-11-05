import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  fetchReleaseManifest,
  getArtifact,
  DEFAULT_UNRELEASED_MANIFEST,
} from "../services/releaseManifest";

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

  it("parses valid release manifest JSON", async () => {
    const mockData = {
      manifestVersion: "1.0.0",
      repository: "CodeExplorer430/goldtech-itsm-itam-rma",
      lastUpdated: "2026-11-05T00:00:00Z",
      releases: [
        {
          platform: "windows-x64",
          packageType: "exe",
          version: "1.0.0",
          minimumOs: "Windows 10",
          buildSha: "abc12345",
          fileSize: 1048576,
          checksumSha256: "deadbeef",
          signatureStatus: "verified",
          distributionUrl: "https://example.com/wpf.exe",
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
    expect(manifest.releases[0].buildSha).toBe("abc12345");
  });

  it("finds specific artifact by platform and packageType", () => {
    const artifact = getArtifact(DEFAULT_UNRELEASED_MANIFEST, "windows-x64", "exe");
    expect(artifact).toBeDefined();
    expect(artifact?.packageType).toBe("exe");
    expect(artifact?.isAvailable).toBe(false);
  });
});
