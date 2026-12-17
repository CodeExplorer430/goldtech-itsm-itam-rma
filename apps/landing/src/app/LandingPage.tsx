import {
  ArrowRight,
  Building2,
  Info,
  Menu,
  X,
} from "lucide-react";
import { useEffect, useState } from "react";
import { ApplicationCarousel } from "../components/ApplicationCarousel";
import { BrandLogo } from "../components/BrandLogo";
import { ThemeToggle } from "../components/ThemeToggle";
import { useReveal } from "../hooks/useReveal";
import { resolvePortalUrl } from "../lib/portalUrl";
import { fetchReleaseManifest, getArtifact } from "../services/releaseManifest";
import { ReleaseManifest } from "../types/release";
import {
  DEMO_DISCLAIMER,
  NAV_LINKS,
  RECORD_BOUNDARIES,
  ROLE_MATRIX,
  SECURITY_CONTROLS,
  WORKFLOW_STEPS,
} from "./landingContent";

const PORTAL_URL = resolvePortalUrl(import.meta.env.VITE_PORTAL_URL, {
  isDev: import.meta.env.DEV,
  approvedOriginsRaw: import.meta.env.VITE_APPROVED_PORTAL_ORIGINS,
  devFallback: import.meta.env.DEV ? "https://localhost:5173" : undefined,
});

function LandingBackground() {
  return (
    <div className="landing-background" aria-hidden="true">
      <svg viewBox="0 0 1600 1000" preserveAspectRatio="xMidYMid slice">
        <path className="landing-route landing-route--primary" vectorEffect="non-scaling-stroke" d="M-120 180C240 24 520 350 870 202S1370 42 1730 260" />
        <path className="landing-route landing-route--secondary" vectorEffect="non-scaling-stroke" d="M-120 470C250 250 650 570 1010 405S1430 270 1740 480" />
        <path className="landing-route landing-route--gold" vectorEffect="non-scaling-stroke" d="M-110 750C250 510 530 900 920 690S1370 520 1710 810" />
        <path className="landing-route landing-route--quiet" vectorEffect="non-scaling-stroke" d="M260-100C560 210 250 470 640 630S1110 790 1400 1110" />
        <path className="landing-route landing-route--gold landing-route--short" vectorEffect="non-scaling-stroke" d="M80 1080C300 720 700 735 990 930S1450 930 1700 610" />
      </svg>
    </div>
  );
}

export function LandingPage() {
  const [manifest, setManifest] = useState<ReleaseManifest | null>(null);
  const [mobileNavOpen, setMobileNavOpen] = useState(false);
  const appsReveal = useReveal<HTMLElement>();
  const workflowReveal = useReveal<HTMLElement>();
  const rolesReveal = useReveal<HTMLElement>();
  const securityReveal = useReveal<HTMLElement>();
  const hqReveal = useReveal<HTMLElement>();

  useEffect(() => {
    const controller = new AbortController();
    fetchReleaseManifest("/manifests/releases.json", { signal: controller.signal }).then((next) => {
      if (!controller.signal.aborted) {
        setManifest(next);
      }
    });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    if (!mobileNavOpen) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        setMobileNavOpen(false);
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [mobileNavOpen]);

  const windowsZip = manifest ? getArtifact(manifest, "windows-x64", "zip") : undefined;
  const androidApk = manifest ? getArtifact(manifest, "android-arm64", "apk") : undefined;

  return (
    <div className="relative isolate min-h-screen bg-canvas text-ink transition-colors duration-200">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:top-4 focus:left-4 focus:z-50 focus:rounded-lg focus:bg-brand-strong focus:px-4 focus:py-2.5 focus:text-sm focus:font-semibold focus:text-on-brand focus:shadow-lg"
      >
        Skip to main content
      </a>

      <LandingBackground />

      <header className="sticky top-0 z-40 border-b border-line bg-canvas/95 backdrop-blur">
        <div className="mx-auto grid min-h-20 max-w-[1440px] grid-cols-[1fr_auto] items-center gap-4 px-5 sm:px-8 lg:grid-cols-[1fr_auto_1fr] lg:px-12">
          <a href="/" className="shrink-0" aria-label="Goldtech service portal home">
            <BrandLogo variant="landing" />
          </a>
          <nav className="hidden items-center gap-6 lg:flex xl:gap-7" aria-label="Landing page navigation">
            {NAV_LINKS.map((link) => (
              <a
                key={link.href}
                className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink"
                href={link.href}
              >
                {link.label}
              </a>
            ))}
          </nav>
          <div className="flex items-center justify-end gap-3 sm:gap-5">
            <ThemeToggle />
            <a
              className="landing-primary-action group hidden min-h-10 items-center gap-2 rounded-lg bg-brand-strong px-4 text-sm font-semibold text-on-brand shadow-[0_5px_14px_rgba(19,84,143,0.2)] hover:bg-brand-hover sm:inline-flex"
              href={PORTAL_URL}
            >
              Sign in to web portal
              <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
            </a>
            <button
              type="button"
              className="inline-flex size-10 items-center justify-center rounded-lg border border-line bg-surface text-ink-muted transition hover:border-brand/40 hover:bg-surface-secondary hover:text-ink lg:hidden"
              aria-expanded={mobileNavOpen}
              aria-controls="landing-mobile-nav"
              aria-label={mobileNavOpen ? "Close navigation menu" : "Open navigation menu"}
              onClick={() => setMobileNavOpen((open) => !open)}
            >
              {mobileNavOpen ? <X className="size-5" aria-hidden="true" /> : <Menu className="size-5" aria-hidden="true" />}
            </button>
          </div>
        </div>

        <nav
          id="landing-mobile-nav"
          aria-label="Mobile navigation"
          hidden={!mobileNavOpen}
          className={mobileNavOpen ? "border-t border-line bg-canvas px-5 py-4 sm:px-8 lg:hidden" : "hidden"}
        >
          <div className="flex flex-col gap-1">
            {NAV_LINKS.map((link) => (
              <a
                key={link.href}
                href={link.href}
                onClick={() => setMobileNavOpen(false)}
                className="rounded-lg px-3 py-2.5 text-sm font-semibold text-ink-muted transition hover:bg-surface-secondary hover:text-ink"
              >
                {link.label}
              </a>
            ))}
            <a
              href={PORTAL_URL}
              onClick={() => setMobileNavOpen(false)}
              className="landing-primary-action mt-2 inline-flex min-h-11 items-center justify-center gap-2 rounded-lg bg-brand-strong px-4 text-sm font-semibold text-on-brand hover:bg-brand-hover sm:hidden"
            >
              Sign in to web portal
              <ArrowRight className="size-4" aria-hidden="true" />
            </a>
          </div>
        </nav>
      </header>

      <main id="main-content" tabIndex={-1} className="relative z-10 focus:outline-none">
        {/* Hero Section */}
        <section id="system" className="relative overflow-hidden">
          <div className="mx-auto grid min-h-[540px] max-w-[1440px] items-start gap-12 px-5 pt-8 pb-12 sm:px-8 sm:pt-12 sm:pb-16 lg:grid-cols-[minmax(0,0.92fr)_minmax(500px,1.08fr)] lg:gap-14 lg:px-12">
            <div className="landing-hero-copy max-w-2xl">
              <h1 className="landing-enter-1 text-5xl leading-[0.98] font-semibold tracking-[-0.035em] text-balance text-ink sm:text-6xl xl:text-[5.25rem]">
                IT support made easier to track.
              </h1>
              <p className="landing-enter-2 mt-7 max-w-[62ch] text-lg leading-8 text-ink-muted">
                Report a computer problem online, or ask IT in person, by phone, VoIP or Viber. IT staff can record requests, track repairs and maintenance, and keep equipment and customer product service records in one place.
              </p>
              <div className="landing-enter-3 mt-9 flex flex-col gap-3 sm:flex-row">
                <a
                  className="landing-primary-action group inline-flex min-h-12 items-center justify-center gap-2 rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand shadow-[0_8px_20px_rgba(19,84,143,0.22)] hover:bg-brand-hover"
                  href={PORTAL_URL}
                >
                  Sign in to web portal
                  <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
                </a>
                <a
                  className="landing-secondary-action inline-flex min-h-12 items-center justify-center rounded-lg border border-brand/40 px-5 text-sm font-semibold text-brand hover:bg-surface-secondary"
                  href="#apps"
                >
                  View client software
                </a>
              </div>
              <p className="landing-enter-3 mt-5 flex items-start gap-2 text-sm text-ink-muted">
                <Info className="mt-0.5 size-4 shrink-0 text-brand" aria-hidden="true" />
                <span>{DEMO_DISCLAIMER}</span>
              </p>
            </div>

            {/* Visual Hero Service Record */}
            <div className="landing-enter-4 relative mx-auto w-full max-w-[680px] pb-8 sm:pb-12 lg:mt-5">
              <div className="absolute top-8 right-0 bottom-0 left-8 rounded-2xl border border-gold-ink/20 bg-gold sm:-right-4 sm:left-10" aria-hidden="true" />
              <div className="landing-hero-card relative overflow-hidden rounded-2xl bg-brand-strong p-6 text-on-brand">
                <div className="flex items-center justify-between gap-4 border-b border-on-brand/15 pb-4">
                  <div>
                    <p className="text-sm font-semibold">Example support record</p>
                    <p className="mt-0.5 font-mono text-xs text-on-brand-muted tabular-nums">TCK-2026-0042 · Hardware Support</p>
                  </div>
                  <span className="rounded-full bg-on-brand/15 px-3 py-1 text-xs font-semibold">Assigned</span>
                </div>
                <div className="grid gap-5 py-6 sm:grid-cols-[minmax(0,1fr)_184px]">
                  <div>
                    <h2 className="text-2xl font-semibold tracking-[-0.02em] text-balance">Workstation powers on but no display</h2>
                    <p className="mt-2 text-sm leading-6 text-on-brand-muted">
                      An employee reports a display problem by phone. IT records the request and adds findings and repair notes as work progresses.
                    </p>
                  </div>
                  <div className="rounded-xl bg-surface p-4 text-ink">
                    <p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Example equipment</p>
                    <p className="mt-1 font-mono text-xs font-semibold text-brand tabular-nums">GT-AST-00042</p>
                    <p className="mt-1 text-xs text-ink-muted">Dell OptiPlex 7010 SFF</p>
                    <span className="mt-2 inline-block rounded-full bg-warning/10 px-2 py-0.5 text-[11px] font-semibold text-warning">In repair</span>
                  </div>
                </div>
                <div className="flex flex-wrap items-center justify-between gap-3 border-t border-on-brand/15 pt-4 text-xs text-on-brand-muted">
                  <span>Received by: Phone</span>
                  <span>Status: Assigned</span>
                  <span>Next: Technician checks</span>
                </div>
              </div>
            </div>
          </div>
        </section>

        {/* System Applications & Software Distribution */}
        <section
          id="apps"
          ref={appsReveal.ref}
          className={`landing-reveal py-16 sm:py-20 ${appsReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-8 max-w-2xl sm:mb-10">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] text-balance sm:text-4xl">
                Three applications, one set of records
              </h2>
              <p className="mt-3 text-base leading-7 text-ink-muted">
                Use the web portal for requests and equipment records, Windows for repair work, and Android for on-site equipment checks. Downloads include SHA-256 checksums.
              </p>
            </div>

            <ApplicationCarousel
              portalUrl={PORTAL_URL}
              windowsZip={windowsZip}
              androidApk={androidApk}
            />
          </div>
        </section>

        {/* Everyday Workflow */}
        <section
          id="workflow"
          ref={workflowReveal.ref}
          className={`landing-reveal landing-translucent-surface border-y border-line py-16 sm:py-20 ${workflowReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-8 max-w-2xl sm:mb-10">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] text-balance sm:text-4xl">
                How everyday IT work is recorded
              </h2>
              <p className="mt-3 text-base leading-7 text-ink-muted">
                Employees can still ask for help the usual way. IT records requests and work in the system so the next person can see what has been done and what is pending.
              </p>
            </div>

            <ol className="grid gap-6 md:grid-cols-2 xl:grid-cols-4">
              {WORKFLOW_STEPS.map(({ step, title, platform, icon: Icon, detail }) => (
                <li
                  key={step}
                  className="landing-interactive-card flex flex-col justify-between rounded-2xl border border-line bg-surface p-6"
                >
                  <div>
                    <div className="flex items-center justify-between gap-3">
                      <span className="flex size-10 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                        <Icon className="size-5" aria-hidden="true" />
                      </span>
                      <span className="rounded-full bg-gold-soft px-2.5 py-1 font-mono text-xs font-semibold text-gold-ink tabular-nums">
                        Step {step} · {platform}
                      </span>
                    </div>
                    <h3 className="mt-5 text-lg font-semibold tracking-[-0.01em] text-ink">{title}</h3>
                    <p className="mt-2.5 text-sm leading-6 text-ink-muted">{detail}</p>
                  </div>
                </li>
              ))}
            </ol>
          </div>
        </section>

        {/* Separate Records for Different Kinds of Work */}
        <section id="boundaries" className="landing-boundary-surface py-16 text-on-brand sm:py-20">
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl sm:mb-12">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] text-balance sm:text-4xl">
                Separate records for different kinds of work
              </h2>
              <p className="mt-3 text-base leading-7 text-on-brand-muted">
                Employee support, company equipment and customer-owned products have distinct records and access permissions.
              </p>
            </div>

            <div className="grid gap-6 md:grid-cols-3">
              {RECORD_BOUNDARIES.map(({ icon: Icon, title, detail }) => (
                <article key={title} className="rounded-2xl border border-on-brand/15 bg-on-brand/6 p-6">
                  <div className="flex items-center gap-3">
                    <span className="flex size-11 items-center justify-center rounded-xl bg-on-brand/10 text-gold">
                      <Icon className="size-5" aria-hidden="true" />
                    </span>
                    <h3 className="text-lg font-semibold">{title}</h3>
                  </div>
                  <p className="mt-4 text-sm leading-6 text-on-brand-muted">{detail}</p>
                </article>
              ))}
            </div>
          </div>
        </section>

        {/* Role & Platform Ownership Matrix */}
        <section
          id="roles"
          ref={rolesReveal.ref}
          className={`landing-reveal py-16 sm:py-20 ${rolesReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-8 max-w-2xl sm:mb-10">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] text-balance sm:text-4xl">
                Who uses the system
              </h2>
              <p className="mt-3 text-base leading-7 text-ink-muted">
                These are application permissions, not new job positions. Authorized staff may perform more than one role. Paper signatures and purchase approvals remain part of the existing process.
              </p>
            </div>

            <div className="landing-carousel overflow-x-auto rounded-2xl border border-line bg-surface">
              <table
                className="w-full min-w-[680px] border-collapse text-left text-sm"
                aria-label="Application roles and responsibilities"
              >
                <caption className="sr-only">
                  Application roles, client applications, and permitted responsibilities
                </caption>
                <thead>
                  <tr className="border-b border-line bg-surface-secondary/70 text-xs font-semibold tracking-wide text-ink-muted uppercase">
                    <th scope="col" className="px-6 py-4">Role</th>
                    <th scope="col" className="px-6 py-4">Application</th>
                    <th scope="col" className="px-6 py-4">What they can do</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {ROLE_MATRIX.map((row) => (
                    <tr key={row.role} className="transition-colors hover:bg-surface-secondary/40">
                      <td className="px-6 py-4 font-semibold text-ink">{row.role}</td>
                      <td className="px-6 py-4 font-mono text-xs text-brand">{row.surface}</td>
                      <td className="px-6 py-4 leading-6 text-ink-muted">{row.responsibilities}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </section>

        {/* Access, Documentation Assistance & Everyday Fit */}
        <section
          id="security"
          ref={securityReveal.ref}
          className={`landing-reveal landing-translucent-surface border-t border-line py-16 sm:py-20 ${securityReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-8 max-w-2xl sm:mb-10">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] text-balance sm:text-4xl">
                Access, notes and everyday fit
              </h2>
              <p className="mt-3 text-base leading-7 text-ink-muted">
                Access is limited to authorized staff and records. Changes are traceable, note-writing help stays human-reviewed, and required paper approvals remain outside the software.
              </p>
            </div>

            <div className="grid gap-6 md:grid-cols-2">
              {SECURITY_CONTROLS.map(({ icon: Icon, title, detail }) => (
                <article
                  key={title}
                  className="landing-interactive-card rounded-2xl border border-line bg-surface p-6"
                >
                  <span className="flex size-11 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                    <Icon className="size-5" aria-hidden="true" />
                  </span>
                  <h3 className="mt-5 text-lg font-semibold text-ink">{title}</h3>
                  <p className="mt-2.5 text-sm leading-6 text-ink-muted">{detail}</p>
                </article>
              ))}
            </div>
          </div>
        </section>

        {/* Architectural Banner & Portal CTA */}
        <section
          ref={hqReveal.ref}
          className={`landing-reveal relative overflow-hidden border-t border-line py-20 text-on-brand ${hqReveal.visible ? "is-visible" : ""}`}
        >
          <div className="landing-hq-backdrop absolute inset-0" aria-hidden="true" />
          <div
            className="absolute inset-0 bg-gradient-to-r from-[#07192d]/94 via-[#0c2947]/88 to-[#07192d]/82"
            aria-hidden="true"
          />
          <div className="relative z-10 mx-auto grid max-w-[1440px] items-center gap-10 px-5 sm:px-8 lg:grid-cols-[minmax(0,1.2fr)_auto] lg:px-12">
            <div className="max-w-2xl">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
                Enter the service portal
              </h2>
              <p className="mt-3 text-base leading-7 text-on-brand-muted">
                This site is the public project showcase and client download page. Open the separate operational Web Service Portal to sign in to the academic staging environment for employee IT support, company equipment records, customer product servicing and account management.
              </p>
              <p className="mt-4 inline-flex items-center gap-2 text-xs font-medium text-on-brand-muted/90">
                <Building2 className="size-4 text-gold" aria-hidden="true" />
                IT support · Equipment maintenance · Product servicing
              </p>
            </div>
            <div className="flex flex-col gap-3 sm:flex-row">
              <a
                className="landing-primary-action group inline-flex min-h-12 items-center justify-center gap-2 rounded-lg bg-on-brand px-6 text-sm font-semibold text-brand-strong shadow-lg hover:bg-on-brand/92"
                href={PORTAL_URL}
              >
                Sign in to web portal
                <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
              </a>
              <a
                className="landing-secondary-action inline-flex min-h-12 items-center justify-center rounded-lg border border-on-brand/35 px-5 text-sm font-semibold text-on-brand hover:bg-on-brand/10"
                href="#apps"
              >
                Download client builds
              </a>
            </div>
          </div>
        </section>
      </main>

      {/* Footer */}
      <footer className="landing-footer-surface border-t border-line py-8 text-sm text-ink-muted">
        <div className="mx-auto flex max-w-[1440px] flex-col gap-3 px-5 sm:px-8 md:flex-row md:items-center md:justify-between lg:px-12">
          <p>{DEMO_DISCLAIMER}</p>
          <p className="text-xs text-ink-muted">Employee support · Equipment records · Customer product servicing</p>
        </div>
      </footer>
    </div>
  );
}
