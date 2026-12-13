import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, it, expect, vi, beforeEach } from "vitest";
import {
  APPROVED_DOWNLOAD_ORIGINS,
  fetchReleaseManifest,
  getArtifact,
  isSafeDistributionUrl,
  isValidSha256Hex,
  DEFAULT_UNRELEASED_MANIFEST,
} from "../services/releaseManifest";
import { ReleaseManifest } from "../types/release";

const EMPTY_FILE_SHA256 =
  "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
const APPROVED_ORIGIN = APPROVED_DOWNLOAD_ORIGINS[0];
const VALID_CHECKSUM = "a".repeat(64);

function makeValidManifest(overrides: Record<string, unknown> = {}) {
  return {
    manifestVersion: "1.0.0",
    repository: "CodeExplorer430/goldtech-itsm-itam-rma",
    lastUpdated: "2026-12-12T13:44:00Z",
    releases: [
      {
        platform: "windows-x64",
        packageType: "zip",
        architecture: "x64",
        version: "1.0.0",
        minimumOs: "Windows 11 24H2 x64",
        buildSha: "abc12345",
        fileSize: 1048576,
        checksumSha256: VALID_CHECKSUM,
        signatureStatus: "signed",
        distributionUrl: `${APPROVED_ORIGIN}/releases/v1.0.0/wpf-x64.zip`,
        publishedAt: "2026-12-12T13:44:00Z",
        isAvailable: true,
      },
    ],
    ...overrides,
  };
}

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

  it("aborts and returns DEFAULT_UNRELEASED_MANIFEST on fetch timeout", async () => {
    vi.spyOn(global, "fetch").mockImplementationOnce((_input, init) => {
      return new Promise((_resolve, reject) => {
        const signal = init?.signal;
        if (signal?.aborted) {
          reject(new DOMException("Aborted", "AbortError"));
          return;
        }
        signal?.addEventListener("abort", () => {
          reject(new DOMException("Aborted", "AbortError"));
        });
      });
    });

    const manifest = await fetchReleaseManifest("/manifests/releases.json", {
      timeoutMs: 25,
    });
    expect(manifest).toEqual(DEFAULT_UNRELEASED_MANIFEST);
  });

  it("honors caller AbortSignal cancellation before and during fetch", async () => {
    const preAborted = new AbortController();
    preAborted.abort();
    const fetchSpy = vi.spyOn(global, "fetch");

    const preResult = await fetchReleaseManifest("/manifests/releases.json", {
      signal: preAborted.signal,
    });
    expect(preResult).toEqual(DEFAULT_UNRELEASED_MANIFEST);
    expect(fetchSpy).not.toHaveBeenCalled();

    const callerController = new AbortController();
    fetchSpy.mockImplementationOnce((_input, init) => {
      return new Promise((_resolve, reject) => {
        init?.signal?.addEventListener("abort", () => {
          reject(new DOMException("Caller aborted", "AbortError"));
        });
      });
    });

    const pending = fetchReleaseManifest("/manifests/releases.json", {
      signal: callerController.signal,
      timeoutMs: 10_000,
    });
    callerController.abort();
    const abortedResult = await pending;
    expect(abortedResult).toEqual(DEFAULT_UNRELEASED_MANIFEST);
  });

  it("returns DEFAULT_UNRELEASED_MANIFEST on invalid JSON or malformed manifest schema", async () => {
    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => {
        throw new SyntaxError("Unexpected token");
      },
    } as unknown as Response);
    expect(await fetchReleaseManifest()).toEqual(DEFAULT_UNRELEASED_MANIFEST);

    for (const invalidBody of [
      null,
      [],
      { manifestVersion: "", repository: "x", lastUpdated: "y", releases: [] },
      { manifestVersion: "1.0.0", repository: "", lastUpdated: "y", releases: [{}] },
      { manifestVersion: "1.0.0", repository: "x", lastUpdated: "", releases: [{}] },
      { manifestVersion: "1.0.0", repository: "x", lastUpdated: "y", releases: [] },
    ]) {
      vi.spyOn(global, "fetch").mockResolvedValueOnce({
        ok: true,
        json: async () => invalidBody,
      } as Response);
      expect(await fetchReleaseManifest()).toEqual(DEFAULT_UNRELEASED_MANIFEST);
    }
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

    expect(DEFAULT_UNRELEASED_MANIFEST.releases.every((r) => r.checksumSha256 === null)).toBe(true);
    expect(DEFAULT_UNRELEASED_MANIFEST.releases.every((r) => !r.isAvailable)).toBe(true);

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

  it("parses valid verified release manifest with approved HTTPS origin and allowed signatureStatus", async () => {
    const mockData = makeValidManifest();

    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => mockData,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases).toHaveLength(1);
    expect(manifest.releases[0].isAvailable).toBe(true);
    expect(manifest.releases[0].packageType).toBe("zip");
    expect(manifest.releases[0].signatureStatus).toBe("signed");
    expect(manifest.releases[0].buildSha).toBe("abc12345");
    expect(manifest.releases[0].fileSize).toBe(1048576);
    expect(manifest.releases[0].checksumSha256).toBe(VALID_CHECKSUM);
    expect(manifest.releases[0].distributionUrl).toBe(
      `${APPROVED_ORIGIN}/releases/v1.0.0/wpf-x64.zip`
    );
  });

  it("rejects unauthorized download origins, non-https URLs, and loopback hosts", async () => {
    expect(isSafeDistributionUrl("http://insecure.example.com/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("//protocol-relative.example.com/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("javascript:alert(1)")).toBe(false);
    expect(isSafeDistributionUrl("https://evil.example.com/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("https://localhost:5173/app.zip")).toBe(false);
    expect(isSafeDistributionUrl("/downloads/goldtech-x64.zip")).toBe(true);
    expect(isSafeDistributionUrl(`${APPROVED_ORIGIN}/releases/app.apk`)).toBe(true);

    const unauthorizedManifest = makeValidManifest({
      releases: [
        {
          ...makeValidManifest().releases[0],
          distributionUrl: "https://unapproved.example.com/goldtech-x64.zip",
        },
      ],
    });

    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => unauthorizedManifest,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases).toHaveLength(1);
    expect(manifest.releases[0].distributionUrl).toBeNull();
    expect(manifest.releases[0].isAvailable).toBe(false);
  });

  it("fails closed on invalid 64-hex checksum, non-positive or oversized fileSize, and unavailable packages", async () => {
    expect(isValidSha256Hex("A".repeat(64))).toBe(true);
    expect(isValidSha256Hex("a".repeat(63))).toBe(false);
    expect(isValidSha256Hex("z".repeat(64))).toBe(false);
    expect(isValidSha256Hex(` ${"a".repeat(64)} `)).toBe(false);

    const baseArtifact = makeValidManifest().releases[0];
    const mixedManifest = makeValidManifest({
      releases: [
        { ...baseArtifact, checksumSha256: "not-a-valid-sha256" },
        { ...baseArtifact, platform: "android-arm64", packageType: "apk", fileSize: 0 },
        {
          ...baseArtifact,
          platform: "android-universal",
          packageType: "apk",
          fileSize: 9 * 1024 * 1024 * 1024,
        },
      ],
    });

    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => mixedManifest,
    } as Response);

    const manifest = await fetchReleaseManifest();
    expect(manifest.releases).toHaveLength(3);
    expect(manifest.releases[0].checksumSha256).toBeNull();
    expect(manifest.releases[0].isAvailable).toBe(false);
    expect(manifest.releases[0].distributionUrl).toBeNull();
    expect(manifest.releases[1].isAvailable).toBe(false);
    expect(manifest.releases[1].fileSize).toBe(0);
    expect(manifest.releases[2].isAvailable).toBe(false);
    expect(manifest.releases[2].fileSize).toBe(0);

    const unavailableManifest = makeValidManifest({
      releases: [
        {
          ...baseArtifact,
          isAvailable: false,
          fileSize: 0,
          checksumSha256: null,
          distributionUrl: null,
        },
      ],
    });
    vi.spyOn(global, "fetch").mockResolvedValueOnce({
      ok: true,
      json: async () => unavailableManifest,
    } as Response);
    const unavailable = await fetchReleaseManifest();
    expect(unavailable.releases).toHaveLength(1);
    expect(unavailable.releases[0].isAvailable).toBe(false);
    expect(unavailable.releases[0].distributionUrl).toBeNull();
  });

  it("rejects disallowed signatureStatus values and falls back when no valid artifacts remain", async () => {
    const baseArtifact = makeValidManifest().releases[0];
    for (const disallowed of ["verified", "self-signed", "not-applicable", "unknown"]) {
      vi.spyOn(global, "fetch").mockResolvedValueOnce({
        ok: true,
        json: async () =>
          makeValidManifest({
            releases: [{ ...baseArtifact, signatureStatus: disallowed }],
          }),
      } as Response);

      const manifest = await fetchReleaseManifest();
      expect(manifest).toEqual(DEFAULT_UNRELEASED_MANIFEST);
    }
  });
});
