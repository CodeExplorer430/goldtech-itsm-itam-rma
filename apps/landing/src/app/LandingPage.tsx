import {
  ArrowRight,
  Boxes,
  Building2,
  ClipboardCheck,
  FileCheck2,
  KeyRound,
  LifeBuoy,
  LockKeyhole,
  MonitorCog,
  PackageCheck,
  QrCode,
  ShieldCheck,
  Smartphone,
  Sparkles,
  Users,
  ExternalLink,
} from "lucide-react";
import { useEffect, useState } from "react";
import { BrandLogo } from "../components/BrandLogo";
import { ThemeToggle } from "../components/ThemeToggle";
import { DownloadPanel } from "../components/DownloadPanel";
import { useReveal } from "../hooks/useReveal";
import { fetchReleaseManifest, getArtifact, isSafeDistributionUrl } from "../services/releaseManifest";
import { ReleaseManifest } from "../types/release";

const RAW_PORTAL_URL = (import.meta.env.VITE_PORTAL_URL || "").trim();
const PORTAL_URL = isSafeDistributionUrl(RAW_PORTAL_URL) ? RAW_PORTAL_URL : "https://localhost:5173";

const WORKFLOW_STEPS = [
  {
    step: "1",
    title: "Structured Intake in Web",
    platform: "Web Portal",
    icon: ClipboardCheck,
    detail:
      "Employees submit support tickets, IT administrators register company hardware with server-issued tags, and service staff log external customer RMA equipment separately.",
  },
  {
    step: "2",
    title: "Scoped Assignment & Queue",
    platform: "Supervisor Control",
    icon: Users,
    detail:
      "Supervisors route requests to assigned technicians with optimistic concurrency guards, ensuring only authorized operators see or modify scoped operational records.",
  },
  {
    step: "3",
    title: "Bench Diagnostics & Field QR",
    platform: "Windows & Android",
    icon: QrCode,
    detail:
      "Technicians capture verified diagnoses, component replacements, and RMA assessments on Windows x64, while field technicians scan opaque QR tags and submit inspections on Android.",
  },
  {
    step: "4",
    title: "Printable Sign-Off & Audit Trail",
    platform: "External Accountability",
    icon: FileCheck2,
    detail:
      "Completed tickets and released RMA cases produce printable service records with dedicated physical signature lines while immutable audit entries preserve every state transition.",
  },
] as const;

const ROLE_MATRIX = [
  {
    role: "Employees / Requesters",
    surface: "Web Service Portal",
    responsibilities: "Submit support requests, track permitted status history, and confirm resolution closure.",
  },
  {
    role: "IT Asset Administrators",
    surface: "Web Service Portal",
    responsibilities: "Register Goldtech-owned hardware, manage custody handovers, and print server-issued QR labels.",
  },
  {
    role: "Service Desk / RMA Staff",
    surface: "Web Service Portal",
    responsibilities: "Log external customer/retailer product intake, track assessment readiness, and record authorized RMA release.",
  },
  {
    role: "Bench & Field Technicians",
    surface: "Windows Workbench · Android Field",
    responsibilities: "Record verified diagnoses, log component replacements, assess RMA equipment, and complete on-site QR inspections.",
  },
  {
    role: "Supervisors",
    surface: "Web · Windows (Read-Only) · Android",
    responsibilities: "Assign queues, coordinate manual intake (phone, walk-in, Viber, VoIP), and review operational summaries.",
  },
] as const;

const SECURITY_CONTROLS = [
  {
    icon: KeyRound,
    title: "Role-Scoped Sessions & Revocation",
    detail:
      "Browser sessions use HttpOnly, Secure, SameSite=Strict cookies paired with anti-forgery CSRF verification; native Windows and Android clients authenticate via revocable Bearer tokens.",
  },
  {
    icon: ShieldCheck,
    title: "Concurrency & Append-Only Audit",
    detail:
      "State transitions enforce If-Match version checks and idempotency keys inside atomic database transactions, recording immutable operational history without silent overwrites.",
  },
  {
    icon: Sparkles,
    title: "Human-Reviewed Documentation Drafting",
    detail:
      "Optional AI drafting refines narrative wording only when explicitly enabled and qualified; original text stays preserved, manual workflows stay independent, and humans review every edit.",
  },
] as const;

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
  const appsReveal = useReveal<HTMLElement>();
  const workflowReveal = useReveal<HTMLElement>();
  const rolesReveal = useReveal<HTMLElement>();
  const securityReveal = useReveal<HTMLElement>();
  const hqReveal = useReveal<HTMLElement>();

  useEffect(() => {
    fetchReleaseManifest().then(setManifest);
  }, []);

  const windowsZip = manifest ? getArtifact(manifest, "windows-x64", "zip") : undefined;
  const androidApk = manifest ? getArtifact(manifest, "android-arm64", "apk") : undefined;

  return (
    <div className="relative isolate min-h-screen bg-canvas text-ink transition-colors duration-200">
      <LandingBackground />

      <header className="sticky top-0 z-40 border-b border-line bg-canvas/95 backdrop-blur">
        <div className="mx-auto grid min-h-20 max-w-[1440px] grid-cols-[1fr_auto] items-center gap-4 px-5 sm:px-8 md:grid-cols-[1fr_auto_1fr] lg:px-12">
          <a href="/" className="shrink-0" aria-label="Goldtech service portal home">
            <BrandLogo variant="landing" />
          </a>
          <nav className="hidden items-center gap-6 lg:gap-7 md:flex" aria-label="Landing page navigation">
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#system">System</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#apps">Applications</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#workflow">Workflow</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#roles">Roles</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#security">Security</a>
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
        <section id="system" className="relative overflow-hidden">
          <div className="mx-auto grid min-h-[540px] max-w-[1440px] items-start gap-14 px-5 pt-8 pb-12 sm:px-8 sm:pt-10 sm:pb-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(520px,1.1fr)] lg:px-12">
            <div className="landing-hero-copy max-w-2xl">
              <h1 className="landing-enter-1 text-5xl leading-[0.98] font-semibold tracking-[-0.035em] text-balance text-ink sm:text-6xl xl:text-[5.25rem]">
                Service work, one accountable record.
              </h1>
              <p className="landing-enter-2 mt-7 max-w-[62ch] text-lg leading-8 text-ink-muted">
                Employee support, Goldtech-owned assets, and external product service stay connected without mixing ownership or technical responsibilities.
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
              <p className="landing-enter-3 mt-5 flex items-center gap-2 text-sm text-ink-muted">
                <LockKeyhole className="size-4 shrink-0 text-brand" aria-hidden="true" />
                Identity, permissions, and service workflow records are managed centrally by Goldtech.
              </p>
            </div>

            {/* Visual Hero Service Record */}
            <div className="landing-enter-4 relative mx-auto w-full max-w-[680px] pb-8 sm:pb-12 lg:mt-5">
              <div className="absolute top-8 -right-5 bottom-0 left-10 rounded-2xl border border-gold-ink/20 bg-gold" aria-hidden="true" />
              <div className="relative overflow-hidden rounded-2xl border border-brand/20 bg-brand-strong p-6 text-on-brand shadow-xl">
                <div className="flex items-center justify-between gap-4 border-b border-on-brand/15 pb-4">
                  <div>
                    <p className="text-sm font-semibold">Shared Service Record</p>
                    <p className="mt-0.5 font-mono text-xs text-on-brand-muted">TCK-2026-0042 · Hardware Support</p>
                  </div>
                  <span className="rounded-full bg-on-brand/15 px-3 py-1 text-xs font-semibold">Assigned</span>
                </div>
                <div className="grid gap-5 py-6 sm:grid-cols-[minmax(0,1fr)_180px]">
                  <div>
                    <h2 className="text-2xl font-semibold tracking-[-0.02em]">Workstation powers on but no display</h2>
                    <p className="mt-2 text-sm leading-6 text-on-brand-muted">
                      Original employee request remains immutable in Web, while diagnostic assessment and component replacements are executed in the Desktop Workbench.
                    </p>
                  </div>
                  <div className="rounded-xl bg-surface p-4 text-ink">
                    <p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Linked Asset</p>
                    <p className="mt-1 font-mono text-xs font-semibold text-brand">GT-AST-00042</p>
                    <p className="mt-1 text-xs text-ink-muted">Dell OptiPlex 7010 SFF</p>
                    <span className="mt-2 inline-block rounded-full bg-warning/10 px-2 py-0.5 text-[11px] font-semibold text-warning">InRepair</span>
                  </div>
                </div>
                <div className="flex flex-wrap items-center justify-between gap-3 border-t border-on-brand/15 pt-4 text-xs text-on-brand-muted">
                  <span>Intake: Web Portal</span>
                  <span>Status: Verified Diagnosis</span>
                  <span>Workflow: Technician Review</span>
                </div>
              </div>
            </div>
          </div>
        </section>

        {/* System Applications & Software Distribution */}
        <section
          id="apps"
          ref={appsReveal.ref}
          className={`landing-reveal py-16 ${appsReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">Client software ecosystem</h2>
              <p className="mt-3 text-base text-ink-muted">
                Each client is tailored to its operational role, with downloadable packages and SHA-256 checksums for verification.
              </p>
            </div>

            <div className="grid gap-6 lg:grid-cols-3">
              {/* Web Portal Card */}
              <article className="landing-interactive-card rounded-2xl border border-line bg-surface p-6 flex flex-col justify-between">
                <div>
                  <div className="flex items-center gap-3">
                    <span className="flex size-11 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                      <LifeBuoy className="size-5" aria-hidden="true" />
                    </span>
                    <div>
                      <h3 className="text-lg font-semibold">Web Service Portal</h3>
                      <p className="text-xs text-ink-muted">Browser · Web Application</p>
                    </div>
                  </div>
                  <p className="mt-4 text-sm leading-6 text-ink-muted">
                    Employee helpdesk intake, IT hardware asset administration, printable QR labels, and customer RMA registration with HttpOnly cookie security and CSRF protection.
                  </p>
                </div>
                <div className="mt-6 pt-4 border-t border-line">
                  <a
                    href={PORTAL_URL}
                    className="landing-primary-action inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-lg bg-brand px-4 text-sm font-semibold text-on-brand hover:bg-brand-hover"
                  >
                    Open Web Portal <ExternalLink className="size-4" aria-hidden="true" />
                  </a>
                </div>
              </article>

              {/* Windows & Android Packages */}
              <div className="lg:col-span-2 space-y-4">
                <DownloadPanel
                  icon={MonitorCog}
                  title="Technician Service Workbench"
                  platform="Windows"
                  description="Assigned technical bench work, verified diagnostic findings, component replacement history, and printable service reports."
                  wide={true}
                  packages={[
                    { type: "zip", label: "Portable ZIP", artifact: windowsZip },
                  ]}
                />

                <DownloadPanel
                  icon={Smartphone}
                  title="Field Companion"
                  platform="Android"
                  description="On-site physical QR scanning, assigned inspection queues, asset specification lookup, and persisted condition reporting."
                  packages={[
                    { type: "apk", label: "Evaluation APK", artifact: androidApk },
                  ]}
                />
              </div>
            </div>
          </div>
        </section>

        {/* End-to-End Service Workflow */}
        <section
          id="workflow"
          ref={workflowReveal.ref}
          className={`landing-reveal landing-translucent-surface border-y border-line py-16 ${workflowReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
                End-to-end service lifecycle
              </h2>
              <p className="mt-3 text-base text-ink-muted">
                Every stage hands off structured state through one central API so intake, diagnostics, field inspections, and returns stay synchronized.
              </p>
            </div>

            <ol className="grid gap-6 md:grid-cols-2 xl:grid-cols-4">
              {WORKFLOW_STEPS.map(({ step, title, platform, icon: Icon, detail }) => (
                <li
                  key={step}
                  className="landing-interactive-card rounded-2xl border border-line bg-surface p-6 flex flex-col justify-between"
                >
                  <div>
                    <div className="flex items-center justify-between gap-3">
                      <span className="flex size-10 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                        <Icon className="size-5" aria-hidden="true" />
                      </span>
                      <span className="font-mono text-xs font-semibold text-gold-ink bg-gold-soft px-2.5 py-1 rounded-full">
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

        {/* Clear System Boundaries */}
        <section id="boundaries" className="landing-boundary-surface py-16 text-on-brand">
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="max-w-2xl mb-12">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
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
                    <LifeBuoy className="size-5" aria-hidden="true" />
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
                    <Boxes className="size-5" aria-hidden="true" />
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
                    <PackageCheck className="size-5" aria-hidden="true" />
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

        {/* Role & Platform Ownership Matrix */}
        <section
          id="roles"
          ref={rolesReveal.ref}
          className={`landing-reveal py-16 ${rolesReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
                Platform ownership by role
              </h2>
              <p className="mt-3 text-base text-ink-muted">
                Every operational role works inside the client built for its task, while paper signatures and purchase approvals stay cleanly outside the software boundary.
              </p>
            </div>

            <div className="overflow-x-auto rounded-2xl border border-line bg-surface">
              <table className="w-full min-w-[680px] border-collapse text-left text-sm">
                <thead>
                  <tr className="border-b border-line bg-surface-secondary/70 text-xs font-semibold uppercase tracking-wide text-ink-muted">
                    <th className="px-6 py-4">Operational Role</th>
                    <th className="px-6 py-4">Primary Client Surface</th>
                    <th className="px-6 py-4">Scoped Responsibilities</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {ROLE_MATRIX.map((row) => (
                    <tr key={row.role} className="transition-colors hover:bg-surface-secondary/40">
                      <td className="px-6 py-4 font-semibold text-ink">{row.role}</td>
                      <td className="px-6 py-4 font-mono text-xs text-brand">{row.surface}</td>
                      <td className="px-6 py-4 text-ink-muted leading-6">{row.responsibilities}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </section>

        {/* Security & Governance Architecture */}
        <section
          id="security"
          ref={securityReveal.ref}
          className={`landing-reveal landing-translucent-surface border-t border-line py-16 ${securityReveal.visible ? "is-visible" : ""}`}
        >
          <div className="mx-auto max-w-[1440px] px-5 sm:px-8 lg:px-12">
            <div className="mb-10 max-w-2xl">
              <h2 className="text-3xl font-semibold tracking-[-0.02em] sm:text-4xl">
                Security and accountability controls
              </h2>
              <p className="mt-3 text-base text-ink-muted">
                Built around centralized policy enforcement, verifiable state transitions, and strict separation between digital records and external paper approvals.
              </p>
            </div>

            <div className="grid gap-6 md:grid-cols-3">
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

        {/* Headquarters Architectural Banner & Portal CTA */}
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
                Connect to the authenticated Goldtech International Distributors, Inc. headquarters workspace for employee support, internal hardware administration, and customer product RMA intake.
              </p>
              <p className="mt-4 inline-flex items-center gap-2 text-xs font-medium text-on-brand-muted/90">
                <Building2 className="size-4 text-gold" aria-hidden="true" />
                Headquarters Operations · Centralized RBAC &amp; Audit Control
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
          <p>Goldtech International Distributors, Inc. · Enterprise Service Portal</p>
          <p className="text-xs text-ink-muted">ITSM · ITAM · Customer Product RMA</p>
        </div>
      </footer>
    </div>
  );
}
