import { readFileSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { ApplicationCarousel } from "../components/ApplicationCarousel";
import { ErrorBoundary } from "../components/ErrorBoundary";
import { prefersReducedMotion } from "../hooks/useReveal";
import { isLoopbackHostname, resolvePortalUrl } from "../lib/portalUrl";
import { persistTheme, preferredTheme, ThemeProvider } from "../theme/ThemeContext";

const APPROVED_PORTAL = "https://goldtech-service-portal.onrender.com";

describe("Portal URL validation (F-22)", () => {
  it("rejects missing, localhost, non-HTTPS, credentialed, and unapproved portal URLs outside dev mode", () => {
    for (const invalid of [
      undefined,
      "",
      "   ",
      "https://localhost:5173",
      "https://127.0.0.1:5173",
      "https://[::1]:5173",
      "https://[::]:5173",
      "https://[::ffff:127.0.0.1]:5173",
      "https://[::ffff:7f00:1]:5173",
      "http://goldtech-service-portal.onrender.com",
      "https://evil.example.com",
      "https://user:pass@goldtech-service-portal.onrender.com",
      "https://goldtech-service-portal.onrender.com?next=evil",
      "javascript:alert(1)",
    ]) {
      expect(() => resolvePortalUrl(invalid, { isDev: false })).toThrow();
    }
    expect(isLoopbackHostname("::")).toBe(true);
    expect(isLoopbackHostname("::ffff:7f00:1")).toBe(true);
    expect(isLoopbackHostname("::ffff:127.0.0.1")).toBe(true);
    expect(isLoopbackHostname("goldtech-service-portal.onrender.com")).toBe(false);
  });

  it("accepts approved HTTPS portal origins and allows explicit dev fallback only in dev mode", () => {
    expect(resolvePortalUrl(APPROVED_PORTAL, { isDev: false })).toBe(APPROVED_PORTAL);
    expect(
      resolvePortalUrl("https://staging.example", {
        isDev: false,
        approvedOriginsRaw: "https://staging.example",
      })
    ).toBe("https://staging.example");

    expect(
      resolvePortalUrl(undefined, {
        isDev: true,
        devFallback: "https://localhost:5173",
      })
    ).toBe("https://localhost:5173");
    expect(resolvePortalUrl("https://localhost:5173", { isDev: true })).toBe(
      "https://localhost:5173"
    );
  });

  it("fails closed in ApplicationCarousel when passed an unapproved or insecure portalUrl", () => {
    const html = renderToStaticMarkup(
      <ApplicationCarousel portalUrl="https://unapproved.example.com" />
    );
    expect(html).not.toContain('href="https://unapproved.example.com"');
    expect(html).toContain("Web Portal Unavailable");
    expect(html).toContain('aria-disabled="true"');
  });
});

describe("Landing resilience and security headers (F-43)", () => {
  const originalWindow = globalThis.window;

  afterEach(() => {
    vi.restoreAllMocks();
    if (originalWindow === undefined) {
      delete (globalThis as { window?: unknown }).window;
    } else {
      Object.defineProperty(globalThis, "window", {
        value: originalWindow,
        configurable: true,
        writable: true,
      });
    }
  });

  it("handles restricted localStorage SecurityError without crashing ThemeProvider", () => {
    const restrictedWindow = {
      matchMedia: () => ({ matches: false }),
    };
    Object.defineProperty(restrictedWindow, "localStorage", {
      get() {
        throw new DOMException("Storage access denied", "SecurityError");
      },
      configurable: true,
    });
    Object.defineProperty(globalThis, "window", {
      value: restrictedWindow,
      configurable: true,
      writable: true,
    });

    expect(preferredTheme()).toBe("light");
    expect(() =>
      renderToStaticMarkup(
        <ThemeProvider>
          <div>Safe content</div>
        </ThemeProvider>
      )
    ).not.toThrow();
  });

  it("handles QuotaExceededError during localStorage.setItem without throwing", () => {
    const quotaWindow = {
      localStorage: {
        getItem: () => null,
        setItem: () => {
          throw new DOMException("Storage quota exceeded", "QuotaExceededError");
        },
      },
      matchMedia: () => ({ matches: false }),
    };
    Object.defineProperty(globalThis, "window", {
      value: quotaWindow,
      configurable: true,
      writable: true,
    });

    expect(() => persistTheme("dark")).not.toThrow();
  });

  it("degrades gracefully in prefersReducedMotion when window.matchMedia throws or returns nullish", () => {
    Object.defineProperty(globalThis, "window", {
      value: {
        matchMedia: () => {
          throw new DOMException("matchMedia blocked", "SecurityError");
        },
      },
      configurable: true,
      writable: true,
    });
    expect(prefersReducedMotion()).toBe(false);

    Object.defineProperty(globalThis, "window", {
      value: {
        matchMedia: () => undefined,
      },
      configurable: true,
      writable: true,
    });
    expect(prefersReducedMotion()).toBe(false);
  });

  it("renders accessible ErrorBoundary fallback with zero inline styles and wraps App", () => {
    const healthyHtml = renderToStaticMarkup(
      <ErrorBoundary>
        <div>Healthy child</div>
      </ErrorBoundary>
    );
    expect(healthyHtml).toContain("Healthy child");

    const errorState = ErrorBoundary.getDerivedStateFromError();
    expect(errorState).toEqual({ hasError: true });

    const boundary = new ErrorBoundary({ children: <div>Healthy child</div> });
    boundary.state = errorState;
    expect(() =>
      boundary.componentDidCatch(new Error("internal stack secret"), { componentStack: "" })
    ).not.toThrow();
    const fallbackHtml = renderToStaticMarkup(boundary.render());
    expect(fallbackHtml).toContain('role="alert"');
    expect(fallbackHtml).toContain("Unable to display this page");
    expect(fallbackHtml).toContain("Reload page");
    expect(fallbackHtml).not.toContain("internal stack secret");
    expect(fallbackHtml).not.toMatch(/\sstyle="/);

    const appHtml = renderToStaticMarkup(<App />);
    expect(appHtml).toContain("IT support made easier to track.");
  });

  it("declares explicit HSTS without includeSubDomains or preload in netlify.toml and vercel.json", () => {
    const netlify = readFileSync(path.resolve(process.cwd(), "netlify.toml"), "utf-8");
    const vercel = JSON.parse(
      readFileSync(path.resolve(process.cwd(), "vercel.json"), "utf-8")
    ) as { headers: Array<{ headers: Array<{ key: string; value: string }> }> };

    expect(netlify).toContain('Strict-Transport-Security = "max-age=31536000"');
    expect(netlify).not.toContain("includeSubDomains");
    expect(netlify).not.toContain("preload");

    const hstsHeader = vercel.headers
      .flatMap((rule) => rule.headers)
      .find((header) => header.key === "Strict-Transport-Security");
    expect(hstsHeader?.value).toBe("max-age=31536000");
  });
});
