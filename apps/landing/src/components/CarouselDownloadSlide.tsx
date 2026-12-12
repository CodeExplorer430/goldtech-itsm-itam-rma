import {
  Check,
  Copy,
  Cpu,
  Download,
  ShieldAlert,
  ShieldCheck,
  type LucideIcon,
} from "lucide-react";
import { isSafeDistributionUrl } from "../services/releaseManifest";
import type { PackageType, ReleaseArtifact, SignatureStatus } from "../types/release";

export interface DownloadSlideConfig {
  index: number;
  tabId: string;
  panelId: string;
  platform: string;
  title: string;
  description: string;
  icon: LucideIcon;
  highlights: readonly string[];
  packageLabel: string;
  defaultPackageStatus: string;
  defaultMinOs: string;
  defaultArch: string;
  artifact?: ReleaseArtifact;
}

const SIGNATURE_LABELS: Record<SignatureStatus, string> = {
  verified: "Verified",
  "test-signed": "Test-Signed",
  "self-signed": "Self-Signed",
  unsigned: "Unsigned",
  "not-applicable": "N/A",
};

function formatPackageStatus(packageType: PackageType, signatureStatus: SignatureStatus): string {
  const packageLabel =
    packageType === "zip"
      ? "Portable ZIP"
      : signatureStatus === "verified"
        ? "Release APK"
        : "Evaluation APK";
  return `${packageLabel} · ${SIGNATURE_LABELS[signatureStatus]}`;
}

function formatFileSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return "Pending verified build";
  }
  if (bytes >= 1024 * 1024) {
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }
  return `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

export function CarouselDownloadSlide({
  config,
  isActive,
  copiedKey,
  onCopyChecksum,
}: {
  config: DownloadSlideConfig;
  isActive: boolean;
  copiedKey: string | null;
  onCopyChecksum: (key: string, checksum: string) => void;
}) {
  const {
    index,
    tabId,
    panelId,
    platform,
    title,
    description,
    icon: Icon,
    highlights,
    packageLabel,
    defaultPackageStatus,
    defaultMinOs,
    defaultArch,
    artifact,
  } = config;

  const safeUrl =
    artifact?.isAvailable && isSafeDistributionUrl(artifact.distributionUrl)
      ? artifact.distributionUrl
      : null;
  const isVerified = Boolean(safeUrl && artifact?.signatureStatus === "verified");
  const packageStatus = artifact
    ? formatPackageStatus(artifact.packageType, artifact.signatureStatus)
    : defaultPackageStatus;
  const copyId = `${platform.toLowerCase()}-${packageLabel.toLowerCase()}`;
  const isCopied = copiedKey === copyId;
  const hiddenTabIndex = isActive ? undefined : -1;

  const badge = isVerified ? (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-success/12 px-3 py-1 text-xs font-semibold text-success">
      <ShieldCheck className="size-3.5" aria-hidden="true" />
      Verified Build
    </span>
  ) : safeUrl ? (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-warning/12 px-3 py-1 text-xs font-semibold text-warning">
      <ShieldAlert className="size-3.5" aria-hidden="true" />
      Evaluation Build
    </span>
  ) : (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-surface-secondary px-3 py-1 text-xs font-semibold text-ink-muted">
      <ShieldAlert className="size-3.5" aria-hidden="true" />
      Unreleased / In Verification
    </span>
  );

  const downloadTitle = safeUrl
    ? `Download ${packageLabel} (${artifact?.version ?? "latest"})`
    : `${packageLabel} is unreleased or awaiting verified pipeline build`;

  return (
    <article
      id={panelId}
      role="tabpanel"
      aria-labelledby={tabId}
      aria-roledescription="slide"
      aria-label={`${index + 1} of 3: ${platform} — ${title}`}
      aria-hidden={!isActive}
      className="landing-carousel-slide grid lg:grid-cols-[minmax(0,1.02fr)_minmax(0,0.98fr)] lg:divide-x lg:divide-line"
    >
      {/* Left column: Role overview & operational highlights */}
      <div className="flex flex-col justify-between p-6 sm:p-8 lg:p-10">
        <div>
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div className="flex items-center gap-3.5">
              <span className="flex size-12 shrink-0 items-center justify-center rounded-xl bg-surface-secondary text-brand">
                <Icon className="size-5" aria-hidden="true" />
              </span>
              <div>
                <h3 className="text-xl leading-7 tracking-[-0.015em] text-ink sm:text-2xl">
                  <strong className="font-semibold text-gold-ink">{platform}</strong>
                  <span className="text-ink-muted"> — </span>
                  <span className="font-semibold">{title}</span>
                </h3>
                <p className="mt-0.5 text-xs font-medium text-ink-muted tabular-nums">
                  {artifact ? `v${artifact.version} · ${packageStatus}` : packageStatus}
                </p>
              </div>
            </div>
            {badge}
          </div>

          <p className="mt-5 max-w-[58ch] text-sm leading-6 text-ink-muted sm:text-[15px] sm:leading-7">
            {description}
          </p>

          <ul className="mt-6 space-y-2.5 border-t border-line pt-5">
            {highlights.map((item) => (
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

      {/* Right column: Build verification & download panel */}
      <div className="landing-carousel-pane flex flex-col justify-between border-t border-line p-6 sm:p-8 lg:border-t-0 lg:p-10">
        <div>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm font-semibold text-ink">Package &amp; verification</p>
            <span className="font-mono text-xs text-ink-muted">{packageStatus}</span>
          </div>

          <dl className="mt-4 grid grid-cols-2 gap-x-5 gap-y-3 border-y border-line py-4 text-xs">
            <div>
              <dt className="text-ink-muted">Version</dt>
              <dd className="mt-0.5 font-mono font-medium text-ink tabular-nums">
                {artifact ? `v${artifact.version}` : "Pending manifest"}
              </dd>
            </div>
            <div>
              <dt className="text-ink-muted">Minimum OS</dt>
              <dd className="mt-0.5 font-medium text-ink">{artifact?.minimumOs ?? defaultMinOs}</dd>
            </div>
            <div>
              <dt className="text-ink-muted">Architecture</dt>
              <dd className="mt-0.5 font-mono font-medium text-ink">
                {artifact?.architecture ?? defaultArch}
              </dd>
            </div>
            <div>
              <dt className="text-ink-muted">File size</dt>
              <dd className="mt-0.5 font-mono font-medium text-ink tabular-nums">
                {artifact ? formatFileSize(artifact.fileSize) : "Pending verified build"}
              </dd>
            </div>
            <div className="col-span-2">
              <dt className="inline-flex items-center gap-1 text-ink-muted">
                <Cpu className="size-3" aria-hidden="true" />
                Build SHA
              </dt>
              <dd className="mt-0.5 font-mono font-medium text-ink tabular-nums">
                {artifact && artifact.buildSha !== "unreleased"
                  ? artifact.buildSha.slice(0, 8)
                  : "Pending CI"}
              </dd>
            </div>
          </dl>

          <div className="mt-4">
            <div className="flex items-center justify-between gap-2">
              <span className="text-xs font-medium text-ink-muted">SHA-256 checksum</span>
              {artifact?.checksumSha256 && (
                <button
                  type="button"
                  tabIndex={hiddenTabIndex}
                  onClick={() => onCopyChecksum(copyId, artifact.checksumSha256!)}
                  className="inline-flex cursor-pointer items-center gap-1 rounded-md border border-line bg-surface px-2.5 py-1 text-xs font-semibold text-brand transition hover:border-brand/50 hover:bg-surface-secondary"
                  aria-label={`Copy SHA-256 checksum for ${title}`}
                >
                  {isCopied ? (
                    <>
                      <Check className="size-3" aria-hidden="true" />
                      Copied
                    </>
                  ) : (
                    <>
                      <Copy className="size-3" aria-hidden="true" />
                      Copy SHA-256
                    </>
                  )}
                </button>
              )}
            </div>
            <code className="mt-2 block select-all break-all rounded-lg border border-line bg-surface px-3 py-2 font-mono text-[11px] leading-5 text-ink">
              {artifact?.checksumSha256 ?? "Pending CI verification"}
            </code>
          </div>

          <p className="mt-4 text-xs leading-5 text-ink-muted">
            {artifact?.notes ??
              "Package details and SHA-256 verification values load from the published build manifest when available."}
          </p>
        </div>

        <div className="mt-6 pt-2">
          {safeUrl ? (
            <a
              href={safeUrl}
              rel="noopener noreferrer"
              download
              tabIndex={hiddenTabIndex}
              title={downloadTitle}
              className="landing-primary-action inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-lg bg-brand-strong px-5 text-sm font-semibold text-on-brand hover:bg-brand-hover"
            >
              <Download className="size-4" aria-hidden="true" />
              Download {packageLabel}
            </a>
          ) : (
            <button
              type="button"
              disabled
              tabIndex={hiddenTabIndex}
              aria-disabled="true"
              title={downloadTitle}
              className="inline-flex min-h-11 w-full cursor-not-allowed items-center justify-center gap-2 rounded-lg border border-line bg-surface px-5 text-sm font-semibold text-ink-muted opacity-70"
            >
              <Download className="size-4" aria-hidden="true" />
              Download {packageLabel}
            </button>
          )}
        </div>
      </div>
    </article>
  );
}
