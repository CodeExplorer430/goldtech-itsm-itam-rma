import { readFileSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { LandingPage } from "../app/LandingPage";
import { ApplicationCarousel } from "../components/ApplicationCarousel";
import { getArtifact } from "../services/releaseManifest";
import { ThemeProvider } from "../theme/ThemeContext";
import type { ReleaseArtifact, ReleaseManifest } from "../types/release";

function renderLandingMarkup(): string {
  return renderToStaticMarkup(
    <ThemeProvider>
      <LandingPage />
    </ThemeProvider>
  );
}

describe("LandingPage practical alignment and accessibility", () => {
  it("renders approved practical workflow copy and fictional student-demo disclaimer", () => {
    const html = renderLandingMarkup();

    expect(html).toContain("IT support made easier to track.");
    expect(html).toContain(
      "Report a computer problem online, or ask IT in person, by phone, VoIP or Viber. IT staff can record requests, track repairs and maintenance, and keep equipment and customer product service records in one place."
    );
    expect(html).toContain("Three applications, one set of records");
    expect(html).toContain("Web Service Portal");
    expect(html).toContain("Technician Service Workbench");
    expect(html).toContain("Goldtech Field");
    expect(html).toContain("How everyday IT work is recorded");
    expect(html).toContain("Separate records for different kinds of work");
    expect(html).toContain("Employee Support");
    expect(html).toContain("Internal IT Equipment");
    expect(html).toContain("Customer Product Servicing");
    expect(html).toContain("Help writing service notes");
    expect(html).toContain("Built around existing work");
    expect(html).toContain("Authorized account administrators");
    expect(html).toContain("account activation");
    expect(html).toContain("administrator-assisted password recovery");
    expect(html).toContain("self-service password changes");
    expect(html).toContain("session revocation");
    expect(html).toContain("employee onboarding and offboarding");
    expect(html).toContain("protected account administration");
    expect(html).toContain("public project showcase");
    expect(html).toContain("separate operational Web Service Portal");

    const disclaimer =
      "Student project demonstration developed for Goldtech International Distributors, Inc. All demonstration records are fictional.";
    const disclaimerMatches = html.split(disclaimer).length - 1;
    expect(disclaimerMatches).toBeGreaterThanOrEqual(2);
  });

  it("omits internal protocol jargon and enterprise compliance claims", () => {
    const html = renderLandingMarkup();
    const indexHtml = readFileSync(path.resolve(process.cwd(), "index.html"), "utf-8");
    const manifestRaw = readFileSync(
      path.resolve(process.cwd(), "public/site.webmanifest"),
      "utf-8"
    );

    const forbiddenTerms = [
      "HttpOnly",
      "CSRF",
      "Idempotency-Key",
      "Enterprise Service Portal",
      "enterprise service management",
      "ITSM · ITAM",
      "RBAC",
      "Field Companion",
    ];

    for (const term of forbiddenTerms) {
      expect(html).not.toContain(term);
      expect(indexHtml).not.toContain(term);
      expect(manifestRaw).not.toContain(term);
    }
  });

  it("includes skip link, main landmark id, table column scopes, and mobile menu attributes", () => {
    const html = renderLandingMarkup();

    expect(html).toContain('href="#main-content"');
    expect(html).toMatch(/<main[^>]*id="main-content"/);

    const thTags = html.match(/<th\b[^>]*>/g) ?? [];
    expect(thTags.length).toBe(3);
    for (const th of thTags) {
      expect(th).toContain('scope="col"');
    }
    expect(html).toContain("<caption");
    expect(html).toContain('aria-label="Application roles and responsibilities"');

    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('aria-controls="landing-mobile-nav"');
    expect(html).toContain('id="landing-mobile-nav"');
  });

  it("aligns index.html title and site.webmanifest name with practical copy", () => {
    const indexHtml = readFileSync(path.resolve(process.cwd(), "index.html"), "utf-8");
    const manifest = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "public/site.webmanifest"), "utf-8")
    ) as { name: string };

    expect(indexHtml).toContain(
      "<title>Goldtech Service Portal — IT support made easier to track</title>"
    );
    expect(manifest.name).toBe("Goldtech Service Portal — IT support made easier to track");
  });

  it("renders accessible 3-slide application carousel with zero inline styles", () => {
    const html = renderLandingMarkup();

    expect(html).toContain('role="region"');
    expect(html).toContain('aria-roledescription="carousel"');
    expect(html).toContain('aria-label="Client applications and downloads"');
    expect(html).toContain('role="tablist"');
    expect(html).toContain('role="tab"');
    expect(html).toContain('aria-selected="true"');
    expect(html).toContain('aria-label="Previous application"');
    expect(html).toContain('aria-label="Next application"');
    expect(html).toContain('data-active-slide="0"');
    expect(html).toContain("1 / 3");
    expect(html).toContain("Web Service Portal");
    expect(html).toContain("Windows Workbench");
    expect(html).toContain("Goldtech Field");
    expect(html).toContain("Technician Service Workbench");
    expect(html).toContain('aria-hidden="false"');
    expect(html).toContain('aria-hidden="true"');

    // Strict CSP (style-src 'self'): never emit inline style attributes
    expect(html).not.toMatch(/\sstyle="/);
  });

  it("renders verified manifest metadata, copyable SHA-256, and fail-closed download links in ApplicationCarousel", () => {
    const publicManifest = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "public/manifests/releases.json"), "utf-8")
    ) as ReleaseManifest;
    const windowsZip = getArtifact(publicManifest, "windows-x64", "zip");
    const androidApk = getArtifact(publicManifest, "android-arm64", "apk");

    const html = renderToStaticMarkup(
      <ApplicationCarousel
        portalUrl="https://goldtech-service-portal.onrender.com"
        windowsZip={windowsZip}
        androidApk={androidApk}
      />
    );

    expect(html).toContain("Open Web Portal");
    expect(html).toContain('href="https://goldtech-service-portal.onrender.com"');
    expect(html).toContain("Download Portable ZIP");
    expect(html).toContain("Download Evaluation APK");
    expect(html).toContain("Portable ZIP · Unsigned");
    expect(html).toContain("Evaluation APK · Test-Signed");
    expect(html).toContain(windowsZip?.checksumSha256 ?? "");
    expect(html).toContain(androidApk?.checksumSha256 ?? "");
    expect(html).toContain('aria-label="Copy SHA-256 checksum for Technician Service Workbench"');
    expect(html).toContain('aria-label="Copy SHA-256 checksum for Goldtech Field"');
    expect(html).not.toMatch(/\sstyle="/);

    const unsafeArtifact: ReleaseArtifact = {
      platform: "windows-x64",
      packageType: "zip",
      architecture: "x64",
      version: "1.0.0",
      minimumOs: "Windows 11 24H2 x64",
      buildSha: "deadbeef",
      fileSize: 1024,
      checksumSha256: null,
      signatureStatus: "unsigned",
      distributionUrl: "http://insecure.example.com/app.zip",
      publishedAt: null,
      isAvailable: true,
    };

    const unsafeHtml = renderToStaticMarkup(
      <ApplicationCarousel
        portalUrl="https://goldtech-service-portal.onrender.com"
        windowsZip={unsafeArtifact}
      />
    );

    expect(unsafeHtml).not.toContain('href="http://insecure.example.com/app.zip"');
    expect(unsafeHtml).toContain('aria-disabled="true"');
  });
});
