import {
  ArrowRight,
  Boxes,
  LifeBuoy,
  LockKeyhole,
  MonitorCog,
  PackageCheck,
  Smartphone,
  ExternalLink,
} from "lucide-react";
import { useEffect, useState } from "react";
import { BrandLogo } from "../components/BrandLogo";
import { ThemeToggle } from "../components/ThemeToggle";
import { DownloadPanel } from "../components/DownloadPanel";
import { fetchReleaseManifest, getArtifact } from "../services/releaseManifest";
import { ReleaseManifest } from "../types/release";

const PORTAL_URL = import.meta.env.VITE_PORTAL_URL || "http://localhost:5173";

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

  useEffect(() => {
    fetchReleaseManifest().then(setManifest);
  }, []);

  const windowsExe = manifest ? getArtifact(manifest, "windows-x64", "exe") : undefined;
  const windowsMsi = manifest ? getArtifact(manifest, "windows-x64", "msi") : undefined;
  const androidApk = manifest ? getArtifact(manifest, "android-arm64", "apk") : undefined;

  return (
    <div className="relative isolate min-h-screen bg-canvas text-ink transition-colors duration-200">
      <LandingBackground />

      <header className="sticky top-0 z-40 border-b border-line bg-canvas/95 backdrop-blur">
        <div className="mx-auto grid min-h-20 max-w-[1440px] grid-cols-[1fr_auto] items-center gap-4 px-5 sm:px-8 md:grid-cols-[1fr_auto_1fr] lg:px-12">
          <a href="/" className="shrink-0" aria-label="Goldtech service portal home">
            <BrandLogo variant="landing" />
          </a>
          <nav className="hidden items-center gap-7 md:flex" aria-label="Landing page navigation">
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#system">System</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#apps">Applications</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#boundaries">Boundaries</a>
          </nav>
          <div className="flex items-center justify-end gap-5">
            <ThemeToggle />
            <a
              className="landing-primary-action group hidden min-h-10 items-center gap-2 rounded-lg bg-brand-strong px-4 text-sm font-semibold text-on-brand shadow-[0_5px_14px_rgba(19,84,143,0.2)] hover:bg-brand-hover sm:inline-flex"
              href={PORTAL_URL}
            >
              Sign in to web portal
              <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
            </a>
          </div>
        </div>
      </header>

      <main className="relative z-10">
        {/* Hero Section */}
        <section className="relative overflow-hidden">
          <div className="mx-auto grid min-h-[540px] max-w-[1440px] items-start gap-14 px-5 pt-8 pb-12 sm:px-8 sm:pt-10 sm:pb-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(520px,1.1fr)] lg:px-12">
            <div className="landing-hero-copy max-w-2xl">
              <h1 className="landing-hero-title text-5xl leading-[0.98] font-semibold tracking-[-0.035em] text-balance text-ink sm:text-6xl xl:text-[5.25rem]">
                Service work, one accountable record.
              </h1>
              <p className="landing-hero-lede mt-7 max-w-[62ch] text-lg leading-8 text-ink-muted">
                Employee support, Goldtech-owned assets, and external product service stay connected without mixing ownership or technical responsibilities.
              </p>
              <div className="landing-hero-actions mt-9 flex flex-col gap-3 sm:flex-row">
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
              <p className="landing-hero-note mt-5 flex items-center gap-2 text-sm text-ink-muted">
                <LockKeyhole className="size-4 text-brand" aria-hidden="true" />
                The ASP.NET Core API remains the sole authority for identity, permissions, and workflow state.
              </p>
            </div>

            {/* Visual Hero Service Record */}
            <div className="landing-hero-visual relative mx-auto w-full max-w-[680px] pb-8 sm:pb-12 lg:mt-5">
              <div className="absolute top-8 -right-5 bottom-0 left-10 rounded-2xl border border-gold-ink/20 bg-gold" aria-hidden="true" />
              <div className="relative overflow-hidden rounded-2xl border border-brand/20 bg-brand-strong p-6 text-on-brand shadow-xl">
                <div className="flex items-center justify-between gap-4 border-b border-on-brand/15 pb-4">
                  <div>
                    <p className="text-sm font-semibold">Authoritative Shared Record</p>
                    <p className="mt-0.5 font-mono text-xs text-on-brand-muted">TCK-2026-0042 · Pilot Verification</p>
                  </div>
                  <span className="rounded-full bg-on-brand/15 px-3 py-1 text-xs font-semibold">Assigned</span>
                </div>
                <div className="grid gap-5 py-6 sm:grid-cols-[minmax(0,1fr)_180px]">
                  <div>
                    <h2 className="text-2xl font-semibold tracking-[-0.02em]">Workstation powers on but no display</h2>
                    <p className="mt-2 text-sm leading-6 text-on-brand-muted">
                      Original employee request remains immutable in Web, while diagnostic assessment and component replacements are executed in the WPF Workbench.
                    </p>
                  </div>
                  <div className="rounded-xl border border-line bg-surface p-4 text-ink shadow-sm">
                    <p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Linked Asset</p>
                    <p className="mt-1 font-mono text-xs font-semibold text-brand">GT-AST-00042</p>
                    <p className="mt-1 text-xs text-ink-muted">Dell Precision 3660</p>
                    <span className="mt-2 inline-block rounded-full bg-amber-500/10 px-2 py-0.5 text-[11px] font-semibold text-amber-700">InRepair</span>
                  </div>
                </div>
                <div className="flex flex-wrap items-center justify-between gap-3 border-t border-on-brand/15 pt-4 text-xs text-on-brand-muted">
                  <span>Intake: Web Portal</span>
                  <span>ETag: "1-verified"</span>
                  <span>Discipline: ADR-0007 Diagnosis Gate</span>
                </div>
              </div>
            </div>
          </div>
        </section>

        {/* System Applications & Verified Software Distribution */}
        <section id="apps" className="py-16">
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl">
              <span className="font-mono text-xs font-semibold text-gold-ink uppercase">Platform Clients</span>
              <h2 className="mt-2 text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">Client software ecosystem</h2>
              <p className="mt-3 text-base text-ink-muted">
                Each client operates within its strict platform domain. Installers and application packages require verifiable CI release provenance.
              </p>
            </div>

            <div className="grid gap-6 lg:grid-cols-3">
              {/* Web Portal Card */}
              <article className="rounded-2xl border border-line bg-surface p-6 shadow-sm flex flex-col justify-between">
                <div>
                  <div className="flex items-center gap-3">
                    <span className="flex size-11 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                      <LifeBuoy className="size-5" />
                    </span>
                    <div>
                      <h3 className="text-lg font-semibold">Web Service Portal</h3>
                      <p className="text-xs text-ink-muted">Browser • React 19 + TypeScript</p>
                    </div>
                  </div>
                  <p className="mt-4 text-sm leading-6 text-ink-muted">
                    Employee helpdesk intake, IT hardware asset administration, and customer RMA registration with HTTP-only cookie security and CSRF protection.
                  </p>
                </div>
                <div className="mt-6 pt-4 border-t border-line">
                  <a
                    href={PORTAL_URL}
                    className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-lg bg-brand px-4 text-sm font-semibold text-on-brand hover:bg-brand-hover transition"
                  >
                    Open Web Portal <ExternalLink className="size-4" />
                  </a>
                </div>
              </article>

              {/* Windows Technician Workbench */}
              <div className="lg:col-span-2 space-y-4">
                <DownloadPanel
                  icon={MonitorCog}
                  title="Technician Service Workbench"
                  platform="Windows"
                  description="Assigned technical bench work, diagnostic measurements, component replacement verification, and service output."
                  wide={true}
                  packages={[
                    { type: "exe", label: ".NET 10 Self-Contained", artifact: windowsExe },
                    { type: "msi", label: "WiX MSI Installer", artifact: windowsMsi },
                  ]}
                />

                <DownloadPanel
                  icon={Smartphone}
                  title="Field Companion Companion"
                  platform="Android"
                  description="On-site physical QR scanning, assigned inspection tasks, asset spec sheet inspection, and offline-resilient submission."
                  packages={[
                    { type: "apk", label: "Signed Release APK", artifact: androidApk },
                  ]}
                />
              </div>
            </div>
          </div>
        </section>

        {/* Clear System Boundaries */}
        <section id="boundaries" className="landing-boundary-surface py-16 text-on-brand">
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="max-w-2xl mb-12">
              <span className="font-mono text-xs font-semibold text-gold uppercase">Boundary Integrity</span>
              <h2 className="mt-2 text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
                Disciplined domain separation
              </h2>
              <p className="mt-3 text-base text-on-brand-muted">
                Goldtech enforces strict boundaries across platforms and domains. Each transaction is bounded to prevent unauthorized data mixture.
              </p>
            </div>

            <div className="grid gap-6 md:grid-cols-3">
              <article className="rounded-2xl border border-on-brand/15 bg-on-brand/5 p-6">
                <div className="flex items-center gap-3">
                  <span className="flex size-11 items-center justify-center rounded-xl bg-on-brand/10 text-gold">
                    <LifeBuoy className="size-5" />
                  </span>
                  <h3 className="font-semibold text-lg">Employee Support</h3>
                </div>
                <p className="mt-4 text-sm leading-6 text-on-brand-muted">
                  Employees submit requests and monitor progress. Technical diagnostics and component verification remain exclusively inside the technician client.
                </p>
              </article>

              <article className="rounded-2xl border border-on-brand/15 bg-on-brand/5 p-6">
                <div className="flex items-center gap-3">
                  <span className="flex size-11 items-center justify-center rounded-xl bg-on-brand/10 text-gold">
                    <Boxes className="size-5" />
                  </span>
                  <h3 className="font-semibold text-lg">Internal IT Assets</h3>
                </div>
                <p className="mt-4 text-sm leading-6 text-on-brand-muted">
                  Goldtech-owned equipment carries server-issued service tags, opaque QR records, custody logs, component audit history, and technician inspection notes.
                </p>
              </article>

              <article className="rounded-2xl border border-on-brand/15 bg-on-brand/5 p-6">
                <div className="flex items-center gap-3">
                  <span className="flex size-11 items-center justify-center rounded-xl bg-on-brand/10 text-gold">
                    <PackageCheck className="size-5" />
                  </span>
                  <h3 className="font-semibold text-lg">Customer RMA Service</h3>
                </div>
                <p className="mt-4 text-sm leading-6 text-on-brand-muted">
                  External customer and retailer equipment uses isolated service case numbers, fault descriptions, read-only diagnostic assessments, and signed returns.
                </p>
              </article>
            </div>
          </div>
        </section>

        {/* CTA Banner */}
        <section className="landing-translucent-surface py-16 text-center border-t border-line">
          <div className="mx-auto max-w-2xl px-5">
            <span className="mx-auto block h-1 w-12 rounded-full bg-gold" aria-hidden="true" />
            <h2 className="mt-6 text-3xl font-semibold sm:text-4xl">Enter the service portal</h2>
            <p className="mt-3 text-base text-ink-muted">
              Connect to the authenticated operational workspace for employee support, asset administration, and RMA intake.
            </p>
            <a
              className="landing-primary-action group mt-8 inline-flex min-h-12 items-center gap-2 rounded-lg bg-brand-strong px-6 text-sm font-semibold text-on-brand shadow-lg hover:bg-brand-hover transition"
              href={PORTAL_URL}
            >
              Sign in to web portal
              <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
            </a>
          </div>
        </section>
      </main>

      {/* Footer */}
      <footer className="landing-footer-surface border-t border-line py-8 text-sm text-ink-muted">
        <div className="mx-auto flex max-w-[1440px] flex-col gap-3 px-5 sm:px-8 md:flex-row md:items-center md:justify-between lg:px-12">
          <p>Goldtech International Distributors, Inc. · Enterprise Service Portal</p>
          <p>ASP.NET Core Authority · Release Manifest Verified</p>
        </div>
      </footer>
    </div>
  );
}
