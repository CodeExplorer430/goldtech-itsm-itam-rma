import { useRef, useState, type KeyboardEvent, type TouchEvent } from "react";
import {
  Check,
  ChevronLeft,
  ChevronRight,
  ExternalLink,
  Globe,
  LifeBuoy,
  MonitorCog,
  Smartphone,
  type LucideIcon,
} from "lucide-react";
import { tryResolvePortalUrl } from "../lib/portalUrl";
import type { ReleaseArtifact } from "../types/release";
import { CarouselDownloadSlide, type DownloadSlideConfig } from "./CarouselDownloadSlide";

interface ApplicationCarouselProps {
  portalUrl: string;
  windowsZip?: ReleaseArtifact;
  androidApk?: ReleaseArtifact;
}

interface SlideTab {
  id: string;
  panelId: string;
  label: string;
  announcement: string;
  icon: LucideIcon;
}

const SLIDE_TABS: readonly SlideTab[] = [
  {
    id: "app-tab-0",
    panelId: "app-slide-0",
    label: "Web Service Portal",
    announcement: "Web Service Portal",
    icon: LifeBuoy,
  },
  {
    id: "app-tab-1",
    panelId: "app-slide-1",
    label: "Windows Workbench",
    announcement: "Windows — Technician Service Workbench",
    icon: MonitorCog,
  },
  {
    id: "app-tab-2",
    panelId: "app-slide-2",
    label: "Goldtech Field",
    announcement: "Android — Goldtech Field",
    icon: Smartphone,
  },
] as const;

const WEB_CAPABILITIES = [
  "Support request intake and live status tracking",
  "Company equipment registry, custody and printable QR labels",
  "Customer product service intake and authorized return records",
  "Account activation, self-service password changes and assisted recovery",
  "Service summary and traceable update history",
] as const;

const WINDOWS_HIGHLIGHTS = [
  "Assigned repair jobs and technician work queues",
  "Verified diagnostic checks and step-by-step work logs",
  "Component replacement and equipment service history",
  "Customer product assessments and printable service reports",
] as const;

const ANDROID_HIGHLIGHTS = [
  "QR label scanning for on-site equipment lookup",
  "Assigned equipment queue and custody details",
  "On-site condition checks and maintenance observations",
  "Equipment inspection and repair history",
] as const;

export function ApplicationCarousel({
  portalUrl,
  windowsZip,
  androidApk,
}: ApplicationCarouselProps) {
  const [activeIndex, setActiveIndex] = useState(0);
  const [copiedKey, setCopiedKey] = useState<string | null>(null);
  const touchStartRef = useRef<{ x: number; y: number } | null>(null);

  const slideCount = SLIDE_TABS.length;
  const goPrev = () => setActiveIndex((current) => (current + slideCount - 1) % slideCount);
  const goNext = () => setActiveIndex((current) => (current + 1) % slideCount);

  const handleKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.altKey || event.ctrlKey || event.metaKey) return;
    if (event.key === "ArrowLeft") {
      event.preventDefault();
      goPrev();
    } else if (event.key === "ArrowRight") {
      event.preventDefault();
      goNext();
    }
  };

  const handleTouchStart = (event: TouchEvent<HTMLDivElement>) => {
    const touch = event.touches[0];
    if (!touch) return;
    touchStartRef.current = { x: touch.clientX, y: touch.clientY };
  };

  const handleTouchEnd = (event: TouchEvent<HTMLDivElement>) => {
    const start = touchStartRef.current;
    touchStartRef.current = null;
    const touch = event.changedTouches[0];
    if (!start || !touch) return;

    const deltaX = touch.clientX - start.x;
    const deltaY = touch.clientY - start.y;
    if (Math.abs(deltaX) < 48 || Math.abs(deltaX) <= Math.abs(deltaY)) return;

    if (deltaX < 0) {
      goNext();
    } else {
      goPrev();
    }
  };

  const handleCopyChecksum = async (key: string, checksum: string) => {
    if (!navigator.clipboard) return;
    try {
      await navigator.clipboard.writeText(checksum);
      setCopiedKey(key);
      window.setTimeout(() => {
        setCopiedKey((current) => (current === key ? null : current));
      }, 1800);
    } catch {
      // Clipboard access denied; checksum remains selectable text.
    }
  };

  const windowsConfig: DownloadSlideConfig = {
    index: 1,
    tabId: "app-tab-1",
    panelId: "app-slide-1",
    platform: "Windows",
    title: "Technician Service Workbench",
    description:
      "See assigned repair jobs, record checks and actual work done, update component history, assess customer products, and print service reports.",
    icon: MonitorCog,
    highlights: WINDOWS_HIGHLIGHTS,
    packageLabel: "Portable ZIP",
    defaultPackageStatus: "Portable ZIP · Unsigned",
    defaultMinOs: "Windows 11 24H2 x64",
    defaultArch: "x64",
    artifact: windowsZip,
  };

  const androidConfig: DownloadSlideConfig = {
    index: 2,
    tabId: "app-tab-2",
    panelId: "app-slide-2",
    platform: "Android",
    title: "Goldtech Field",
    description:
      "Scan equipment QR labels, view assigned equipment and its details, and record on-site checks or maintenance observations.",
    icon: Smartphone,
    highlights: ANDROID_HIGHLIGHTS,
    packageLabel: "Evaluation APK",
    defaultPackageStatus: "Evaluation APK · Test-Signed",
    defaultMinOs: "Android 7.0 (API 24)+",
    defaultArch: "arm64",
    artifact: androidApk,
  };

  const isWebActive = activeIndex === 0;
  const safePortalUrl = tryResolvePortalUrl(portalUrl, {
    isDev: import.meta.env.DEV,
    approvedOriginsRaw: import.meta.env.VITE_APPROVED_PORTAL_ORIGINS,
  });

  return (
    <div
      role="region"
      aria-roledescription="carousel"
      aria-label="Client applications and downloads"
      onKeyDown={handleKeyDown}
      onTouchStart={handleTouchStart}
      onTouchEnd={handleTouchEnd}
      className="landing-carousel overflow-hidden rounded-2xl border border-line bg-surface"
    >
      <p className="sr-only" aria-live="polite">
        Showing slide {activeIndex + 1} of {slideCount}: {SLIDE_TABS[activeIndex].announcement}
      </p>

      {/* Top segmented platform selector and directional controls */}
      <div className="flex flex-col gap-3 border-b border-line bg-surface-secondary/45 px-4 py-3.5 sm:flex-row sm:items-center sm:justify-between sm:px-6">
        <div
          role="tablist"
          aria-label="Choose client application"
          className="grid grid-cols-1 gap-1.5 rounded-xl border border-line bg-canvas p-1 sm:inline-flex sm:flex-wrap"
        >
          {SLIDE_TABS.map((tab, index) => {
            const TabIcon = tab.icon;
            const selected = activeIndex === index;
            return (
              <button
                key={tab.id}
                id={tab.id}
                type="button"
                role="tab"
                aria-selected={selected}
                aria-controls={tab.panelId}
                onClick={() => setActiveIndex(index)}
                className={`inline-flex min-h-9 cursor-pointer items-center justify-center gap-2 rounded-lg px-3.5 text-xs font-semibold transition sm:text-sm ${
                  selected
                    ? "bg-brand-strong text-on-brand"
                    : "text-ink-muted hover:bg-surface hover:text-ink"
                }`}
              >
                <TabIcon className="size-4 shrink-0" aria-hidden="true" />
                <span>{tab.label}</span>
              </button>
            );
          })}
        </div>

        <div className="flex items-center justify-between gap-3 sm:justify-end">
          <span
            className="font-mono text-xs font-semibold text-ink-muted tabular-nums"
            aria-hidden="true"
          >
            {activeIndex + 1} / {slideCount}
          </span>
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={goPrev}
              aria-label="Previous application"
              className="inline-flex size-9 cursor-pointer items-center justify-center rounded-lg border border-line bg-surface text-ink-muted transition hover:border-brand/45 hover:bg-surface-secondary hover:text-ink"
            >
              <ChevronLeft className="size-4" aria-hidden="true" />
            </button>
            <button
              type="button"
              onClick={goNext}
              aria-label="Next application"
              className="inline-flex size-9 cursor-pointer items-center justify-center rounded-lg border border-line bg-surface text-ink-muted transition hover:border-brand/45 hover:bg-surface-secondary hover:text-ink"
            >
              <ChevronRight className="size-4" aria-hidden="true" />
            </button>
          </div>
        </div>
      </div>

      {/* Horizontal smooth-sliding track (zero inline styles; driven by data-active-slide CSS) */}
      <div className="landing-carousel-viewport overflow-hidden">
        <div className="landing-carousel-track" data-active-slide={activeIndex}>
          {/* Slide 0: Web Service Portal */}
          <article
            id="app-slide-0"
            role="tabpanel"
            aria-labelledby="app-tab-0"
            aria-roledescription="slide"
            aria-label="1 of 3: Web Service Portal"
            aria-hidden={!isWebActive}
            className="landing-carousel-slide grid lg:grid-cols-[minmax(0,1.02fr)_minmax(0,0.98fr)] lg:divide-x lg:divide-line"
          >
            <div className="flex flex-col justify-between p-6 sm:p-8 lg:p-10">
              <div>
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div className="flex items-center gap-3.5">
                    <span className="flex size-12 shrink-0 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                      <LifeBuoy className="size-5" aria-hidden="true" />
                    </span>
                    <div>
                      <h3 className="text-xl font-semibold leading-7 tracking-[-0.015em] text-ink sm:text-2xl">
                        Web Service Portal
                      </h3>
                      <p className="mt-0.5 text-xs font-medium text-ink-muted">
                        Browser · Web Application
                      </p>
                    </div>
                  </div>
                  <span className="inline-flex items-center gap-1.5 rounded-full bg-success/12 px-3 py-1 text-xs font-semibold text-success">
                    <Globe className="size-3.5" aria-hidden="true" />
                    Browser Ready
                  </span>
                </div>

                <p className="mt-5 max-w-[58ch] text-sm leading-6 text-ink-muted sm:text-[15px] sm:leading-7">
                  Submit or record support requests, check their progress, register company equipment, print QR labels, and record customer product service and returns.
                </p>

                <ul className="mt-6 space-y-2.5 border-t border-line pt-5">
                  {WEB_CAPABILITIES.map((item) => (
                    <li key={item} className="flex items-start gap-2.5 text-sm leading-6 text-ink">
                      <span className="mt-1 flex size-5 shrink-0 items-center justify-center rounded-full bg-surface-secondary text-brand">
                        <Check className="size-3.5" aria-hidden="true" />
                      </span>
                      <span>{item}</span>
                    </li>
                  ))}
                </ul>
              </div>
            </div>

            <div className="landing-carousel-pane flex flex-col justify-between border-t border-line p-6 sm:p-8 lg:border-t-0 lg:p-10">
              <div>
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <p className="text-sm font-semibold text-ink">Direct browser access</p>
                  <span className="font-mono text-xs text-ink-muted">No installer required</span>
                </div>

                <dl className="mt-4 grid grid-cols-2 gap-x-5 gap-y-3 border-y border-line py-4 text-xs">
                  <div>
                    <dt className="text-ink-muted">Compatibility</dt>
                    <dd className="mt-0.5 font-medium text-ink">Modern desktop &amp; mobile browsers</dd>
                  </div>
                  <div>
                    <dt className="text-ink-muted">Deployment</dt>
                    <dd className="mt-0.5 font-medium text-ink">Web-hosted portal</dd>
                  </div>
                  <div>
                    <dt className="text-ink-muted">Session access</dt>
                    <dd className="mt-0.5 font-medium text-ink">Signed-in staff &amp; employees</dd>
                  </div>
                  <div>
                    <dt className="text-ink-muted">Shared records</dt>
                    <dd className="mt-0.5 font-medium text-ink">Live requests, assets &amp; servicing</dd>
                  </div>
                </dl>

                <p className="mt-4 text-sm leading-6 text-ink-muted">
                  Sign in directly from any workstation or mobile browser to log requests, monitor pending repairs, manage company equipment labels, or record customer product intake and returns.
                </p>
              </div>

              <div className="mt-6 pt-2">
                {safePortalUrl ? (
                  <a
                    href={safePortalUrl}
                    tabIndex={isWebActive ? undefined : -1}
                    className="landing-primary-action inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand hover:bg-brand-hover"
                  >
                    Open Web Portal
                    <ExternalLink className="size-4" aria-hidden="true" />
                  </a>
                ) : (
                  <button
                    type="button"
                    disabled
                    aria-disabled="true"
                    tabIndex={isWebActive ? undefined : -1}
                    className="inline-flex min-h-11 w-full cursor-not-allowed items-center justify-center gap-2 rounded-lg border border-line bg-surface px-5 text-sm font-semibold text-ink-muted opacity-70"
                  >
                    Web Portal Unavailable
                  </button>
                )}
              </div>
            </div>
          </article>

          {/* Slide 1: Windows Technician Service Workbench */}
          <CarouselDownloadSlide
            config={windowsConfig}
            isActive={activeIndex === 1}
            copiedKey={copiedKey}
            onCopyChecksum={handleCopyChecksum}
          />

          {/* Slide 2: Android Goldtech Field */}
          <CarouselDownloadSlide
            config={androidConfig}
            isActive={activeIndex === 2}
            copiedKey={copiedKey}
            onCopyChecksum={handleCopyChecksum}
          />
        </div>
      </div>

      {/* Bottom pagination dots and subtle interaction cue */}
      <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line bg-surface-secondary/35 px-5 py-3 sm:px-6">
        <div className="flex items-center gap-2" role="group" aria-label="Application slides">
          {SLIDE_TABS.map((tab, index) => {
            const active = activeIndex === index;
            return (
              <button
                key={tab.panelId}
                type="button"
                onClick={() => setActiveIndex(index)}
                aria-label={`Show ${tab.label}`}
                aria-current={active ? "true" : undefined}
                className={`h-2.5 cursor-pointer rounded-full transition-all ${
                  active ? "w-7 bg-brand" : "w-2.5 bg-line hover:bg-ink-muted/60"
                }`}
              />
            );
          })}
        </div>
        <p className="text-xs text-ink-muted">
          Use left/right arrows or swipe to switch applications
        </p>
      </div>
    </div>
  );
}
