import {
  ArrowRight,
  Boxes,
  CheckCircle2,
  Download,
  LifeBuoy,
  LockKeyhole,
  MonitorCog,
  PackageCheck,
  QrCode,
  Smartphone,
} from "lucide-react";
import { useEffect, useRef } from "react";
import { Link } from "react-router-dom";
import { BrandLogo } from "../components/BrandLogo";
import { ThemeToggle } from "../components/ThemeToggle";
import { useAuth } from "../auth/AuthContext";
import { personas } from "./personas";

const clients = [
  {
    icon: LifeBuoy,
    name: "Web portal",
    platform: "Browser",
    description: "Employee support intake, internal asset administration, and external product intake and return.",
  },
  {
    icon: MonitorCog,
    name: "Technician workbench",
    platform: "Windows",
    description: "Assigned technical work, diagnosis, repair records, work logs, and technical service output.",
  },
  {
    icon: Smartphone,
    name: "Field companion",
    platform: "Android",
    description: "Assigned field tasks, asset QR lookup, and inspection or maintenance observations.",
  },
];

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
  const { user } = useAuth();
  const motionRoot = useRef<HTMLDivElement>(null);
  const workspacePath = personas.find((item) => item.id === user?.personaId)?.defaultPath ?? "/login";
  const workspaceLabel = user ? "Open workspace" : "Sign in to web portal";

  useEffect(() => {
    const root = motionRoot.current;
    if (!root || (typeof window.matchMedia === "function" && window.matchMedia("(prefers-reduced-motion: reduce)").matches)) return;

    const revealTargets = Array.from(root.querySelectorAll<HTMLElement>("[data-scroll-reveal]"));
    root.classList.add("landing-motion-ready");

    if (typeof IntersectionObserver === "undefined") {
      revealTargets.forEach((target) => target.classList.add("is-visible"));
      return;
    }

    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          entry.target.classList.add("is-visible");
          observer.unobserve(entry.target);
        });
      },
      { rootMargin: "0px 0px -12% 0px", threshold: 0.14 },
    );

    revealTargets.forEach((target) => observer.observe(target));
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    const root = motionRoot.current;
    if (!root) return;

    const syncVisibility = () => root.classList.toggle("landing-document-hidden", document.hidden);
    syncVisibility();
    document.addEventListener("visibilitychange", syncVisibility);
    return () => document.removeEventListener("visibilitychange", syncVisibility);
  }, []);

  return (
    <div ref={motionRoot} className="relative isolate min-h-screen bg-canvas text-ink">
      <LandingBackground />
      <header className="sticky top-0 z-40 border-b border-line bg-canvas/95 backdrop-blur">
        <div className="mx-auto grid min-h-20 max-w-[1440px] grid-cols-[1fr_auto] items-center gap-4 px-5 sm:px-8 md:grid-cols-[1fr_auto_1fr] lg:px-12">
          <Link to="/" className="shrink-0" aria-label="Goldtech service portal home">
            <BrandLogo variant="landing" />
          </Link>
          <nav className="hidden items-center gap-7 md:flex" aria-label="Landing page navigation">
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#system">System</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#apps">Apps</a>
            <a className="landing-nav-link text-sm font-semibold text-ink-muted hover:text-ink" href="#boundaries">Boundaries</a>
          </nav>
          <div className="flex items-center justify-end gap-5">
            <ThemeToggle />
            <Link className="landing-primary-action group hidden min-h-10 items-center gap-2 rounded-lg bg-brand-strong px-4 text-sm font-semibold text-on-brand shadow-[0_5px_14px_rgba(19,84,143,0.2)] hover:bg-brand-hover sm:inline-flex" to={workspacePath}>
              {workspaceLabel}<ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
            </Link>
          </div>
        </div>
      </header>

      <main className="relative z-10">
        <section className="relative overflow-hidden">
          <div className="mx-auto grid min-h-[540px] max-w-[1440px] items-start gap-14 px-5 pt-6 pb-12 sm:px-8 sm:pt-8 sm:pb-14 lg:grid-cols-[minmax(0,0.9fr)_minmax(520px,1.1fr)] lg:px-12 lg:pt-8 lg:pb-14">
            <div className="landing-hero-copy max-w-2xl">
              <h1 className="landing-hero-title text-5xl leading-[0.98] font-semibold tracking-[-0.035em] text-balance text-ink sm:text-6xl xl:text-[5.25rem]">
                Service work, one accountable record.
              </h1>
              <p className="landing-hero-lede mt-7 max-w-[62ch] text-lg leading-8 text-ink-muted">
                Employee support, Goldtech-owned assets, and external product service stay connected without mixing ownership or technical responsibilities.
              </p>
              <div className="landing-hero-actions mt-9 flex flex-col gap-3 sm:flex-row">
                <Link className="landing-primary-action group inline-flex min-h-12 items-center justify-center gap-2 rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand shadow-[0_8px_20px_rgba(19,84,143,0.22)] hover:bg-brand-hover" to={workspacePath}>
                  {workspaceLabel}<ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" />
                </Link>
                <a className="landing-secondary-action inline-flex min-h-12 items-center justify-center rounded-lg border border-brand/40 px-5 text-sm font-semibold text-brand hover:bg-surface-secondary" href="#apps">View available apps</a>
              </div>
              <p className="landing-hero-note mt-5 flex items-center gap-2 text-sm text-ink-muted"><LockKeyhole className="size-4 text-brand" aria-hidden="true" />The API remains the authority for identity, permissions, and workflow state.</p>
            </div>

            <div className="landing-hero-visual relative mx-auto w-full max-w-[680px] pb-8 sm:pb-12 lg:mt-5">
              <div className="landing-record-backplate absolute top-8 -right-5 bottom-0 left-10 rounded-2xl border border-gold-ink/20 bg-gold" aria-hidden="true" />
              <div className="landing-record landing-hero-card relative overflow-hidden rounded-2xl border bg-brand-strong p-5 text-on-brand sm:p-7">
                <div className="flex items-center justify-between gap-4 border-b border-on-brand/15 pb-5">
                  <div><p className="text-sm font-semibold">Shared service record</p><p className="mt-1 font-mono text-xs text-on-brand-muted">TCK-2026-0042 · Synthetic</p></div>
                  <span className="rounded-full bg-on-brand/10 px-3 py-1 text-xs font-semibold">Assigned</span>
                </div>
                <div className="grid gap-5 py-7 sm:grid-cols-[minmax(0,1fr)_180px]">
                  <div>
                    <h2 className="text-2xl font-semibold tracking-[-0.02em]">Workstation powers on but no display</h2>
                    <p className="mt-3 text-sm leading-6 text-on-brand-muted">Original employee report remains visible while technical work stays in the technician client.</p>
                  </div>
                  <div className="rounded-xl border border-[#d9e3ef] bg-on-brand p-4 text-[#233449]">
                    <p className="text-xs font-semibold tracking-wide text-[#596a7e] uppercase">Linked asset</p>
                    <p className="mt-2 font-mono text-sm font-bold text-[#13548f]">GT-IT-0027</p>
                    <p className="mt-1 text-sm">Dell OptiPlex 7090</p>
                  </div>
                </div>
                <ol className="landing-record-flow relative grid grid-cols-3 gap-1 border-t border-on-brand/15 pt-5" aria-label="Record ownership flow">
                  <li className="relative z-10 flex flex-col items-start gap-2 py-3"><span className="landing-flow-node"><CheckCircle2 className="size-5 shrink-0 text-gold" aria-hidden="true" /></span><span><strong className="block text-sm">Web intake</strong><small className="text-on-brand-muted">Report preserved</small></span></li>
                  <li className="relative z-10 flex flex-col items-start gap-2 py-3"><span className="landing-flow-node"><MonitorCog className="size-5 shrink-0 text-gold" aria-hidden="true" /></span><span><strong className="block text-sm">WPF work</strong><small className="text-on-brand-muted">Technician-owned</small></span></li>
                  <li className="relative z-10 flex flex-col items-start gap-2 py-3"><span className="landing-flow-node"><QrCode className="size-5 shrink-0 text-gold" aria-hidden="true" /></span><span><strong className="block text-sm">Mobile lookup</strong><small className="text-on-brand-muted">Field-ready</small></span></li>
                </ol>
              </div>
            </div>
          </div>
        </section>

        <section id="system" className="landing-translucent-surface py-14 sm:py-16">
          <div className="mx-auto max-w-[1240px] px-5 sm:px-8 lg:px-12">
            <div className="grid gap-10 lg:grid-cols-[0.55fr_1.45fr] lg:gap-16">
              <div data-scroll-reveal="copy" className="mx-auto flex max-w-lg flex-col justify-center text-center">
                <h2 className="text-3xl font-semibold tracking-[-0.025em] sm:text-4xl">One system. Three focused workspaces.</h2>
                <p className="mt-4 text-base leading-7 text-ink-muted">Each client owns the work it performs. Shared status never transfers authority between clients.</p>
              </div>
              <div data-scroll-reveal="content" className="grid gap-4 md:grid-cols-3">
                {clients.map((client) => {
                  const Icon = client.icon;
                  return (
                    <article key={client.name} className="landing-info-card landing-light-card rounded-2xl border bg-canvas p-5">
                      <div className="flex min-h-11 items-center gap-3">
                        <span className="landing-client-icon flex size-11 shrink-0 items-center justify-center rounded-xl bg-surface-secondary text-brand"><Icon className="size-5" aria-hidden="true" /></span>
                        <h3 className="min-w-0 leading-5 tracking-[-0.01em]"><strong className="block text-xs font-semibold tracking-wide text-gold-ink">{client.platform}</strong><span className="mt-1 block text-sm font-semibold text-ink">{client.name}</span></h3>
                      </div>
                      <p className="mt-5 text-sm leading-6 text-ink-muted">{client.description}</p>
                    </article>
                  );
                })}
              </div>
            </div>
          </div>
        </section>

        <section id="apps" className="py-14 sm:py-16">
          <div className="mx-auto grid max-w-[1240px] gap-10 px-5 sm:px-8 lg:grid-cols-[0.7fr_1.3fr] lg:gap-20 lg:px-12">
            <div data-scroll-reveal="copy" className="mx-auto flex max-w-lg flex-col justify-center text-center"><h2 className="text-4xl leading-[1.05] font-semibold tracking-[-0.025em] sm:text-[2.75rem]">Install packages will appear here.</h2><p className="mt-5 text-lg leading-8 text-ink-muted">Downloads remain disabled until reviewed, signed release artifacts are available. No placeholder starts a download.</p></div>
            <div data-scroll-reveal="content" className="mx-auto grid w-full max-w-[560px] gap-5">
              <DownloadPanel icon={Smartphone} title="Android field companion" platform="Mobile app" description="For assigned field tasks, QR lookup, and inspection observations." downloads={["APK"]} />
              <DownloadPanel icon={MonitorCog} title="Windows technician workbench" platform="Desktop app" description="For technician queues, diagnosis, repair records, and technical documentation." downloads={["MSI", "EXE"]} wide />
            </div>
          </div>
        </section>

        <section id="boundaries" className="landing-boundary-surface border-y border-gold/35 py-14 text-on-brand sm:py-16">
          <div className="mx-auto grid max-w-[1240px] gap-12 px-5 sm:px-8 lg:grid-cols-[0.55fr_1.45fr] lg:gap-16 lg:px-12">
            <div data-scroll-reveal="copy" className="mx-auto flex max-w-lg flex-col justify-center text-center"><h2 className="text-3xl font-semibold tracking-[-0.025em] sm:text-4xl">Clear records prevent costly confusion.</h2><p className="mt-4 text-base leading-7 text-on-brand-muted">The portal keeps ownership and responsibility visible at every handoff.</p></div>
            <div data-scroll-reveal="content" className="grid gap-4 md:grid-cols-3">
              <Boundary icon={LifeBuoy} title="Employee support" text="Employees submit requests and follow permitted updates. Technical execution remains in WPF." />
              <Boundary icon={Boxes} title="Internal assets" text="Goldtech-owned equipment carries custody, service-tag, component, and maintenance history." />
              <Boundary icon={PackageCheck} title="External product service" text="Customer or retailer products use a separate intake, assessment, and physical return workflow." />
            </div>
          </div>
        </section>

        <section className="landing-translucent-surface py-14 text-center sm:py-16">
          <div data-scroll-reveal="center" className="mx-auto max-w-2xl px-5"><span className="mx-auto block h-1 w-12 rounded-full bg-gold" aria-hidden="true" /><h2 className="mt-7 text-3xl font-semibold tracking-[-0.025em] sm:text-4xl">Start with the web portal.</h2><p className="mt-4 text-base leading-7 text-ink-muted">Use the prototype login to review the employee, asset administration, or product-service workspace.</p><Link className="landing-primary-action group mt-8 inline-flex min-h-12 items-center gap-2 rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand shadow-[0_8px_20px_rgba(19,84,143,0.2)] hover:bg-brand-hover" to={workspacePath}>{workspaceLabel}<ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" /></Link></div>
        </section>
      </main>

      <footer className="landing-footer-surface relative z-10 border-t border-line">
        <div className="mx-auto flex max-w-[1240px] flex-col gap-3 px-5 py-8 text-sm text-ink-muted sm:px-8 md:flex-row md:items-center md:justify-between lg:px-12"><p>Goldtech International Distributors, Inc. · Service portal prototype</p><p>Synthetic data · Release downloads unavailable</p></div>
      </footer>
    </div>
  );
}

function DownloadPanel({ icon: Icon, title, platform, description, downloads, wide = false }: { icon: typeof Smartphone; title: string; platform: string; description: string; downloads: string[]; wide?: boolean }) {
  return (
    <article className={`landing-download-panel rounded-2xl p-5 sm:p-6 ${wide ? "bg-brand-strong text-on-brand shadow-[0_14px_38px_rgba(35,52,73,0.12)]" : "landing-light-card border bg-surface text-ink"}`}>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
        <div className="flex min-w-0 items-center gap-3">
          <span className={`flex size-11 shrink-0 items-center justify-center rounded-xl ${wide ? "bg-on-brand/10 text-gold" : "bg-surface-secondary text-brand"}`}>
            <Icon className="size-5" aria-hidden="true" />
          </span>
          <h3 className="text-base leading-6 tracking-[-0.01em] sm:text-lg">
            <strong className={wide ? "text-gold" : "text-gold-ink"}>{platform}</strong>
            <span> - </span>
            <span className="font-semibold">{title}</span>
          </h3>
        </div>
        <span className={`self-end rounded-full px-3 py-1 text-xs font-semibold sm:self-auto ${wide ? "bg-on-brand/10 text-on-brand-muted" : "bg-gold-soft text-gold-ink"}`}>Placeholder</span>
      </div>
      <div className="mt-5 grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center">
        <p className={`max-w-[36ch] text-sm leading-6 ${wide ? "text-on-brand-muted" : "text-ink-muted"}`}>{description}</p>
        <div className={downloads.length > 1 ? "grid grid-cols-2 gap-2" : "flex flex-wrap gap-2 sm:justify-end"}>
          {downloads.map((download) => (
            <button key={download} type="button" disabled className={`inline-flex min-h-11 cursor-not-allowed items-center justify-center gap-2 rounded-lg px-2 text-sm font-semibold opacity-65 ${wide ? "bg-on-brand text-[#13548f]" : "border border-line bg-surface-secondary text-ink"}`} title={`${download} package is not available yet`}>
              <Download className="size-4" aria-hidden="true" />Download {download}
            </button>
          ))}
        </div>
      </div>
    </article>
  );
}

function Boundary({ icon: Icon, title, text }: { icon: typeof LifeBuoy; title: string; text: string }) {
  return (
    <article className="landing-info-card rounded-2xl border border-on-brand/15 bg-on-brand/5 p-5">
      <div className="flex items-center gap-3">
        <span className="flex size-11 shrink-0 items-center justify-center rounded-xl border border-on-brand/15 bg-on-brand/5 text-gold"><Icon className="size-5" aria-hidden="true" /></span>
        <h3 className="font-semibold leading-6 text-on-brand">{title}</h3>
      </div>
      <p className="mt-5 text-sm leading-6 text-on-brand-muted">{text}</p>
    </article>
  );
}
