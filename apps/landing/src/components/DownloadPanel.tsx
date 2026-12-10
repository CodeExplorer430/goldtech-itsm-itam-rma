import { useState } from "react";
import { Check, Copy, Download, LucideIcon, ShieldCheck, ShieldAlert, Cpu } from "lucide-react";
import { isSafeDistributionUrl } from "../services/releaseManifest";
import { PackageType, ReleaseArtifact, SignatureStatus } from "../types/release";

interface DownloadPackage {
  type: PackageType;
  label: string;
  artifact?: ReleaseArtifact;
}

interface DownloadPanelProps {
  icon: LucideIcon;
  title: string;
  platform: string;
  description: string;
  packages: DownloadPackage[];
  wide?: boolean;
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

export function DownloadPanel({
  icon: Icon,
  title,
  platform,
  description,
  packages,
  wide = false,
}: DownloadPanelProps) {
  const [copied, setCopied] = useState(false);
  const primaryArtifact = packages[0]?.artifact;

  const copyChecksum = async () => {
    if (!primaryArtifact?.checksumSha256 || !navigator.clipboard) return;
    try {
      await navigator.clipboard.writeText(primaryArtifact.checksumSha256);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1800);
    } catch {
      // Clipboard access denied; checksum remains selectable text.
    }
  };
  const hasAvailableDownload = packages.some((pkg) =>
    Boolean(pkg.artifact?.isAvailable && isSafeDistributionUrl(pkg.artifact?.distributionUrl))
  );
  const hasSignedDownload = packages.some((pkg) =>
    Boolean(
      pkg.artifact?.isAvailable &&
        isSafeDistributionUrl(pkg.artifact?.distributionUrl) &&
        pkg.artifact.signatureStatus === "verified"
    )
  );

  return (
    <article
      className={`landing-download-panel landing-interactive-card rounded-2xl p-5 sm:p-6 ${
        wide
          ? "bg-brand-strong text-on-brand shadow-[0_14px_38px_rgba(35,52,73,0.12)]"
          : "landing-light-card border border-line bg-surface text-ink"
      }`}
    >
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
        <div className="flex min-w-0 items-center gap-3">
          <span
            className={`flex size-11 shrink-0 items-center justify-center rounded-xl ${
              wide ? "bg-on-brand/10 text-[#ffd87f]" : "bg-surface-secondary text-brand"
            }`}
          >
            <Icon className="size-5" aria-hidden="true" />
          </span>
          <div>
            <h3 className="text-base leading-6 tracking-[-0.01em] sm:text-lg">
              <strong className={wide ? "text-[#ffd87f]" : "text-gold-ink"}>{platform}</strong>
              <span> — </span>
              <span className="font-semibold">{title}</span>
            </h3>
            {primaryArtifact && (
              <p
                className={`mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs tabular-nums ${
                  wide ? "text-on-brand-muted" : "text-ink-muted"
                }`}
              >
                <span>v{primaryArtifact.version}</span>
                <span aria-hidden="true">·</span>
                <span>Min: {primaryArtifact.minimumOs}</span>
                {primaryArtifact.architecture && (
                  <>
                    <span aria-hidden="true">·</span>
                    <span>Arch: {primaryArtifact.architecture}</span>
                  </>
                )}
              </p>
            )}
          </div>
        </div>
        <div className="flex items-center gap-2 self-end sm:self-auto">
          {hasSignedDownload ? (
            <span
              className={`flex items-center gap-1 rounded-full px-3 py-1 text-xs font-semibold ${
                wide ? "bg-on-brand/15 text-on-brand" : "bg-success/10 text-success"
              }`}
            >
              <ShieldCheck className="size-3" aria-hidden="true" /> Verified Build
            </span>
          ) : hasAvailableDownload ? (
            <span
              className={`flex items-center gap-1 rounded-full px-3 py-1 text-xs font-semibold ${
                wide ? "bg-on-brand/15 text-[#ffd87f]" : "bg-warning/10 text-warning"
              }`}
            >
              <ShieldAlert className="size-3" aria-hidden="true" /> Evaluation Build
            </span>
          ) : (
            <span
              className={`flex items-center gap-1 rounded-full px-3 py-1 text-xs font-semibold ${
                wide ? "bg-on-brand/10 text-on-brand-muted" : "bg-warning/10 text-warning"
              }`}
            >
              <ShieldAlert className="size-3" aria-hidden="true" /> Unreleased / In Verification
            </span>
          )}
        </div>
      </div>

      <div className="mt-5 grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-end">
        <div>
          <p className={`max-w-[46ch] text-sm leading-6 ${wide ? "text-on-brand-muted" : "text-ink-muted"}`}>
            {description}
          </p>
          {primaryArtifact && (
            <dl
              className={`mt-3 grid gap-x-5 gap-y-1.5 text-xs sm:grid-cols-2 ${
                wide ? "text-on-brand-muted/90" : "text-ink-muted"
              }`}
            >
              <div className="flex items-center gap-1.5">
                <dt className="font-medium">Package:</dt>
                <dd className="font-mono">
                  {formatPackageStatus(primaryArtifact.packageType, primaryArtifact.signatureStatus)}
                </dd>
              </div>
              <div className="flex items-center gap-1.5 tabular-nums">
                <dt className="font-medium">Size:</dt>
                <dd className="font-mono">{formatFileSize(primaryArtifact.fileSize)}</dd>
              </div>
              <div className="flex items-center gap-1.5">
                <dt className="flex items-center gap-1 font-medium">
                  <Cpu className="size-3" aria-hidden="true" />
                  Build:
                </dt>
                <dd className="font-mono">
                  {primaryArtifact.buildSha === "unreleased"
                    ? "Pending CI"
                    : primaryArtifact.buildSha.slice(0, 8)}
                </dd>
              </div>
              <div className="flex items-start gap-1.5 sm:col-span-2">
                <dt className="shrink-0 font-medium pt-0.5">SHA-256:</dt>
                <dd className="flex flex-wrap items-center gap-2 font-mono break-all">
                  <span>{primaryArtifact.checksumSha256 ?? "Pending CI verification"}</span>
                  {primaryArtifact.checksumSha256 && (
                    <button
                      type="button"
                      onClick={copyChecksum}
                      className={`inline-flex items-center gap-1 rounded-md px-2 py-0.5 font-sans text-[11px] font-semibold transition cursor-pointer ${
                        wide
                          ? "bg-on-brand/12 text-on-brand hover:bg-on-brand/20"
                          : "bg-surface-secondary text-brand hover:bg-brand/10"
                      }`}
                      aria-label={`Copy SHA-256 checksum for ${title}`}
                    >
                      {copied ? (
                        <>
                          <Check className="size-3" aria-hidden="true" />
                          Copied
                        </>
                      ) : (
                        <>
                          <Copy className="size-3" aria-hidden="true" />
                          Copy
                        </>
                      )}
                    </button>
                  )}
                </dd>
              </div>
              {primaryArtifact.notes && (
                <div className="sm:col-span-2">
                  <dt className="sr-only">Release notes</dt>
                  <dd className="leading-5">{primaryArtifact.notes}</dd>
                </div>
              )}
            </dl>
          )}
        </div>

        <div className={packages.length > 1 ? "grid grid-cols-2 gap-2" : "flex flex-wrap gap-2 sm:justify-end"}>
          {packages.map((pkg) => {
            const safeUrl =
              pkg.artifact?.isAvailable && isSafeDistributionUrl(pkg.artifact.distributionUrl)
                ? pkg.artifact.distributionUrl
                : null;
            const titleMsg = safeUrl
              ? `Download ${pkg.label} (${pkg.artifact?.version})`
              : `${pkg.label} is unreleased or awaiting verified pipeline signature`;

            return safeUrl ? (
              <a
                key={pkg.type}
                href={safeUrl}
                rel="noopener noreferrer"
                download
                className={`landing-primary-action inline-flex min-h-11 items-center justify-center gap-2 rounded-lg px-4 text-sm font-semibold ${
                  wide ? "bg-on-brand text-brand shadow hover:bg-on-brand/90" : "bg-brand text-on-brand hover:bg-brand-hover"
                }`}
                title={titleMsg}
              >
                <Download className="size-4" aria-hidden="true" />
                Download {pkg.label}
              </a>
            ) : (
              <button
                key={pkg.type}
                type="button"
                disabled
                className={`inline-flex min-h-11 cursor-not-allowed items-center justify-center gap-2 rounded-lg px-3 text-sm font-semibold opacity-60 ${
                  wide ? "bg-on-brand/20 text-on-brand" : "border border-line bg-surface-secondary text-ink"
                }`}
                title={titleMsg}
                aria-disabled="true"
              >
                <Download className="size-4" aria-hidden="true" />
                Download {pkg.label}
              </button>
            );
          })}
        </div>
      </div>
    </article>
  );
}
