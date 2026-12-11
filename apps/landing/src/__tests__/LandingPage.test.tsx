import { readFileSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { LandingPage } from "../app/LandingPage";
import { ThemeProvider } from "../theme/ThemeContext";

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
});
