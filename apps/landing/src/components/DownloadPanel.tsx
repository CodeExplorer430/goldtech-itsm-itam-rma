import { Download, LucideIcon, ShieldCheck, ShieldAlert, Cpu } from "lucide-react";
import { ReleaseArtifact } from "../types/release";

interface DownloadPanelProps {
  icon: LucideIcon;
  title: string;
  platform: string;
  description: string;
  artifact?: ReleaseArtifact;
  packages: Array<{
    type: "exe" | "msi" | "apk";
    label: string;
    artifact?: ReleaseArtifact;
  }>;
  wide?: boolean;
}

export function DownloadPanel({
  icon: Icon,
  title,
  platform,
  description,
  packages,
  wide = false,
}: DownloadPanelProps) {
  return (
    <article
      className={`landing-download-panel rounded-2xl p-5 sm:p-6 ${
        wide
          ? "bg-brand-strong text-on-brand shadow-[0_14px_38px_rgba(35,52,73,0.12)]"
          : "landing-light-card border border-line bg-surface text-ink"
      }`}
    >
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
        <div className="flex min-w-0 items-center gap-3">
          <span
            className={`flex size-11 shrink-0 items-center justify-center rounded-xl ${
              wide ? "bg-on-brand/10 text-gold" : "bg-surface-secondary text-brand"
            }`}
          >
            <Icon className="size-5" aria-hidden="true" />
          </span>
          <div>
            <h3 className="text-base leading-6 tracking-[-0.01em] sm:text-lg">
              <strong className={wide ? "text-gold" : "text-gold-ink"}>{platform}</strong>
              <span> — </span>
              <span className="font-semibold">{title}</span>
            </h3>
            {packages[0]?.artifact && (
              <p
                className={`text-xs ${
                  wide ? "text-on-brand-muted" : "text-ink-muted"
                } flex items-center gap-2 mt-0.5`}
              >
                <span>v{packages[0].artifact.version}</span>
                <span>•</span>
                <span>Min: {packages[0].artifact.minimumOs}</span>
              </p>
            )}
          </div>
        </div>
        <div className="flex items-center gap-2 self-end sm:self-auto">
          {packages.some((p) => p.artifact?.isAvailable) ? (
            <span className="flex items-center gap-1 rounded-full bg-emerald-500/10 px-3 py-1 text-xs font-semibold text-emerald-600">
              <ShieldCheck className="size-3" /> Verified Build
            </span>
          ) : (
            <span
              className={`flex items-center gap-1 rounded-full px-3 py-1 text-xs font-semibold ${
                wide ? "bg-on-brand/10 text-on-brand-muted" : "bg-amber-500/10 text-amber-700"
              }`}
            >
              <ShieldAlert className="size-3" /> Unreleased / In Verification
            </span>
          )}
        </div>
      </div>

      <div className="mt-5 grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center">
        <div>
          <p className={`max-w-[42ch] text-sm leading-6 ${wide ? "text-on-brand-muted" : "text-ink-muted"}`}>
            {description}
          </p>
          {packages[0]?.artifact && (
            <div className={`mt-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs font-mono ${wide ? "text-on-brand-muted/80" : "text-ink-muted/80"}`}>
              <span className="flex items-center gap-1">
                <Cpu className="size-3" />
                SHA: {packages[0].artifact.buildSha === "unreleased" ? "Pending CI" : packages[0].artifact.buildSha.slice(0, 8)}
              </span>
              <span>
                Sig: {packages[0].artifact.signatureStatus}
              </span>
            </div>
          )}
        </div>

        <div className={packages.length > 1 ? "grid grid-cols-2 gap-2" : "flex flex-wrap gap-2 sm:justify-end"}>
          {packages.map((pkg) => {
            const isAvailable = Boolean(pkg.artifact?.isAvailable && pkg.artifact?.distributionUrl);
            const titleMsg = isAvailable
              ? `Download ${pkg.label} (${pkg.artifact?.version})`
              : `${pkg.label} is unreleased or awaiting verified pipeline signature`;

            return isAvailable ? (
              <a
                key={pkg.type}
                href={pkg.artifact?.distributionUrl || "#"}
                className={`inline-flex min-h-11 items-center justify-center gap-2 rounded-lg px-4 text-sm font-semibold transition ${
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
