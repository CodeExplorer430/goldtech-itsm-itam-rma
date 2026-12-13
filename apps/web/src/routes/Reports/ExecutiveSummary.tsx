import React, { useState, useEffect, useCallback, useMemo, useRef } from "react";
import {
  BarChart3, Clock, CheckCircle2, HardDrive, PackageCheck,
  Printer, RefreshCw, Download, AlertCircle, Lock, Layers, PauseCircle,
} from "lucide-react";
import { OperationalSummary, Ticket } from "../../lib/types";
import { ApiError, formatApiError } from "../../lib/api-client";
import { AnalyticsBundle } from "../../lib/analytics";
import {
  adaptSeedToSummary,
  AnySummaryScope,
  buildSummaryCsv,
  buildSummaryViewModel,
  computeReportsBackoffMs,
  fetchOperationalSummary,
  formatScopeLabel,
  REPORTS_AUTO_REFRESH_INTERVAL_MS,
} from "../../lib/operational-summary";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { DonutShareChart, HorizontalDistributionChart } from "./AnalyticsCharts";

export interface ExecutiveSummaryProps {
  initialSummary?: OperationalSummary;
  initialTickets?: Ticket[];
  initialBundle?: AnalyticsBundle;
  autoRefreshIntervalMs?: number;
}

function formatPrimaryError(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.status === 401) return "Your session expired. Please sign in again to view reports and analytics.";
    if (err.status === 403) return formatApiError(err, "You do not have permission to view this operational report.");
    if (err.status === 429) {
      const waitHint = err.retryAfterSeconds ? ` Retry in ~${err.retryAfterSeconds}s.` : "";
      return `Reports refresh is temporarily rate limited.${waitHint}`;
    }
    return formatApiError(err, "Could not load operational analytics right now.");
  }
  return "Could not reach the server to load operational analytics.";
}

function isAbortError(err: unknown): boolean {
  return err instanceof DOMException && err.name === "AbortError";
}

function scopeBadgeVariant(scope: AnySummaryScope): "info" | "warning" | "neutral" {
  if (scope === "company") return "info";
  if (scope === "assigned") return "warning";
  return "neutral";
}

const KpiCard: React.FC<{
  label: string;
  icon: React.ReactNode;
  value?: React.ReactNode;
  subtitle?: string;
  scope?: AnySummaryScope;
  restrictedHint?: string;
}> = ({ label, icon, value, subtitle, scope, restrictedHint }) => (
  <div className="rounded-xl border border-border-default bg-surface-pure p-4">
    <div className="flex items-center justify-between text-3xs font-bold uppercase tracking-wider text-text-secondary">
      <span>{label}</span>
      {icon}
    </div>
    {value !== undefined ? (
      <>
        <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">{value}</p>
        {subtitle && <span className="text-3xs text-text-secondary">{subtitle}</span>}
      </>
    ) : scope === "restricted" ? (
      <div className="mt-2 space-y-1">
        <Badge variant="neutral">Staff only</Badge>
        <span className="block text-3xs text-text-secondary">{restrictedHint}</span>
      </div>
    ) : null}
  </div>
);

export const ExecutiveSummary: React.FC<ExecutiveSummaryProps> = ({
  initialSummary,
  initialTickets,
  initialBundle,
  autoRefreshIntervalMs = REPORTS_AUTO_REFRESH_INTERVAL_MS,
}) => {
  const seedSummary = useMemo(
    () => adaptSeedToSummary(initialSummary, initialBundle, initialTickets),
    [initialSummary, initialBundle, initialTickets]
  );

  const [summary, setSummary] = useState<OperationalSummary | null>(seedSummary);
  const [isLoading, setIsLoading] = useState(seedSummary === null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [staleMessage, setStaleMessage] = useState<string | null>(null);

  const inFlightRef = useRef(false);
  const abortControllerRef = useRef<AbortController | null>(null);
  const summaryRef = useRef<OperationalSummary | null>(seedSummary);
  const consecutiveErrorsRef = useRef(0);
  const backoffUntilRef = useRef(0);

  summaryRef.current = summary;

  const loadSummary = useCallback(async (mode: "manual" | "auto" = "manual") => {
    if (inFlightRef.current) {
      if (mode === "auto") return;
      abortControllerRef.current?.abort();
    }
    if (mode === "auto" && Date.now() < backoffUntilRef.current) {
      return;
    }

    const controller = new AbortController();
    abortControllerRef.current = controller;
    inFlightRef.current = true;

    if (mode === "manual") {
      setIsLoading(true);
      if (!summaryRef.current) setErrorMessage(null);
    }

    try {
      const next = await fetchOperationalSummary(controller.signal);
      if (abortControllerRef.current !== controller) return;
      consecutiveErrorsRef.current = 0;
      backoffUntilRef.current = 0;
      setSummary(next);
      setErrorMessage(null);
      setStaleMessage(null);
    } catch (err) {
      if (isAbortError(err) || abortControllerRef.current !== controller) return;
      consecutiveErrorsRef.current += 1;
      const retryAfterSeconds = err instanceof ApiError ? err.retryAfterSeconds : undefined;
      backoffUntilRef.current =
        Date.now() + computeReportsBackoffMs(consecutiveErrorsRef.current, retryAfterSeconds);
      const formatted = formatPrimaryError(err);

      if (summaryRef.current) {
        // Keep last verified server summary with an explicit stale-data indicator; never fabricate zeros.
        setStaleMessage(formatted);
        setErrorMessage(null);
      } else {
        setErrorMessage(formatted);
      }
    } finally {
      if (abortControllerRef.current === controller) {
        inFlightRef.current = false;
        abortControllerRef.current = null;
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    if (seedSummary) {
      setSummary(seedSummary);
      setIsLoading(false);
      return;
    }
    void loadSummary("manual");
    return () => {
      abortControllerRef.current?.abort();
      abortControllerRef.current = null;
      inFlightRef.current = false;
    };
  }, [seedSummary, loadSummary]);

  // Low-frequency auto-refresh with tab-switch refresh disabled (prevents request amplification on F-04).
  useAutoRefresh(() => loadSummary("auto"), {
    intervalMs: autoRefreshIntervalMs,
    enabled: !seedSummary && autoRefreshIntervalMs > 0,
    refreshOnVisible: false,
  });

  const view = useMemo(() => (summary ? buildSummaryViewModel(summary) : null), [summary]);

  const handleExportCsv = () => {
    if (!summary) return;
    const csv = buildSummaryCsv(summary);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = `goldtech-operational-summary-${summary.generatedAt.slice(0, 10)}.csv`;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  };

  const lastSyncedLabel = summary?.generatedAt
    ? new Date(summary.generatedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
    : null;

  return (
    <div className="w-full space-y-5">
      {/* Print-Only Official Header */}
      <div className="hidden print:block border-b-2 border-black pb-3 text-center space-y-1">
        <h1 className="text-sm font-black uppercase tracking-widest text-black">
          Goldtech International Distributors, Inc.
        </h1>
        <p className="text-3xs uppercase tracking-wider text-black">
          Operational Reports &amp; Analytics &bull; Generated: {summary?.generatedAt ?? new Date().toISOString()}
        </p>
      </div>

      {/* Header Bar */}
      <div className="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between print:hidden">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <BarChart3 className="h-5 w-5 text-brand-primary shrink-0" aria-hidden="true" />
            <h1 className="text-xl font-bold text-text-primary">Reports &amp; Analytics</h1>
            {view && (
              <Badge variant={scopeBadgeVariant(view.ticketScope)}>
                {formatScopeLabel(view.ticketScope)}
              </Badge>
            )}
            {staleMessage && <Badge variant="warning">Stale data</Badge>}
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            {view ? (
              <>
                Server-computed operational summary ({formatScopeLabel(view.ticketScope).toLowerCase()})
                {lastSyncedLabel ? ` • Updated ${lastSyncedLabel}` : ""}.
              </>
            ) : (
              "Role-scoped operational telemetry across support requests, equipment health, and customer service cases."
            )}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => void loadSummary("manual")}
            isLoading={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Sync</span>
          </Button>
          <Button variant="outline" size="sm" onClick={handleExportCsv} disabled={!view} className="gap-1.5">
            <Download className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Export CSV</span>
          </Button>
          <Button variant="primary" size="sm" onClick={() => window.print()} disabled={!view} className="gap-1.5 bg-brand-primary">
            <Printer className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Print Report</span>
          </Button>
        </div>
      </div>

      {staleMessage && view && (
        <div
          role="status"
          className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-status-warning/30 bg-status-warning/10 p-3.5 text-xs text-text-primary"
        >
          <div className="flex items-start gap-2">
            <AlertCircle className="h-4 w-4 shrink-0 mt-0.5 text-status-warning" aria-hidden="true" />
            <div>
              <p className="font-semibold">Showing last verified snapshot (stale data)</p>
              <p className="text-3xs text-text-secondary mt-0.5">{staleMessage}</p>
            </div>
          </div>
          <Button variant="outline" size="sm" onClick={() => void loadSummary("manual")}>
            Retry Sync
          </Button>
        </div>
      )}

      {errorMessage && !view ? (
        <div role="alert" className="rounded-xl border border-status-danger/30 bg-status-danger/10 p-5 text-xs text-status-danger space-y-3">
          <div className="flex items-start justify-between gap-3">
            <div className="flex items-start gap-2">
              <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
              <div>
                <p className="font-semibold">Operational Analytics Unavailable</p>
                <p className="mt-1">{errorMessage}</p>
              </div>
            </div>
            <Button variant="outline" size="sm" onClick={() => void loadSummary("manual")}>
              Retry
            </Button>
          </div>
          <p className="text-3xs text-text-secondary">
            Metrics and charts are hidden while the server is unreachable or unauthorized so incomplete counts are never shown as live totals.
          </p>
        </div>
      ) : isLoading && !view ? (
        <div className="rounded-xl border border-border-default bg-surface-pure p-10 text-center">
          <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
          <p className="mt-2 text-xs text-text-secondary">Loading operational analytics...</p>
        </div>
      ) : view ? (
        <>
          <div className="grid grid-cols-2 md:grid-cols-3 xl:grid-cols-6 gap-3">
            <KpiCard
              label="Total Requests"
              icon={<Layers className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={view.totalTickets}
              subtitle={
                view.unassignedCount !== null
                  ? `${view.unassignedCount} unassigned open`
                  : formatScopeLabel(view.ticketScope)
              }
            />
            <KpiCard
              label="Active Backlog"
              icon={<Clock className="h-3.5 w-3.5 text-status-warning" aria-hidden="true" />}
              value={view.activeBacklog}
              subtitle="Open + Assigned + In Progress"
            />
            <KpiCard
              label="Pending Work"
              icon={<PauseCircle className="h-3.5 w-3.5 text-status-warning" aria-hidden="true" />}
              value={view.pendingCount}
              subtitle="Awaiting parts, vendor, or employee"
            />
            <KpiCard
              label="Resolution Rate"
              icon={<CheckCircle2 className="h-3.5 w-3.5 text-status-success" aria-hidden="true" />}
              value={`${view.resolutionRatePct}%`}
              subtitle={`${view.completedCount} resolved or closed`}
            />
            <KpiCard
              label="Company Equipment"
              icon={<HardDrive className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={view.assets?.total}
              subtitle={view.assets ? `${view.assets.activeRatePct}% active (${formatScopeLabel(view.assetScope)})` : undefined}
              scope={view.assetScope}
              restrictedHint="AssetAdmin / Supervisor only"
            />
            <KpiCard
              label="Customer RMA Cases"
              icon={<PackageCheck className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={view.rmaCases?.total}
              subtitle={view.rmaCases ? `${view.rmaCases.activeCases} active (${formatScopeLabel(view.rmaScope)})` : undefined}
              scope={view.rmaScope}
              restrictedHint="ServiceStaff / Supervisor / Assigned Tech"
            />
          </div>

          <div className="grid grid-cols-1 lg:grid-cols-12 gap-4">
            <section className="lg:col-span-8 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
                  Support Status Distribution
                </h2>
                <Badge variant={scopeBadgeVariant(view.ticketScope)}>
                  {formatScopeLabel(view.ticketScope)}
                </Badge>
              </div>
              <HorizontalDistributionChart
                items={view.statusDistribution}
                ariaLabel="Support request status distribution"
              />
            </section>

            <section className="lg:col-span-4 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Completion Share</h2>
              <DonutShareChart
                percentage={view.resolutionRatePct}
                primaryLabel="Completed (Resolved + Closed)"
                primaryCount={view.completedCount}
                secondaryLabel="Active Backlog"
                secondaryCount={view.activeBacklog}
                centerCaption="Completed"
                ariaLabel={`Completion share: ${view.resolutionRatePct}% completed`}
                tone="success"
              />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
                  Company Equipment Health
                </h2>
                <Badge variant={scopeBadgeVariant(view.assetScope)}>
                  {view.assets
                    ? `${view.assets.assignedToCustodian} assigned custody`
                    : formatScopeLabel(view.assetScope)}
                </Badge>
              </div>
              {view.assets ? (
                <HorizontalDistributionChart
                  items={view.assets.breakdown}
                  ariaLabel="Company equipment condition distribution"
                  emptyMessage="No company equipment registered."
                />
              ) : (
                <div className="flex items-start gap-2.5 rounded-lg border border-border-default bg-canvas p-4 text-xs text-text-secondary">
                  <Lock className="h-4 w-4 shrink-0 mt-0.5 text-text-secondary" aria-hidden="true" />
                  <p>
                    Restricted to Asset Admins and Supervisors. Support request metrics above reflect only your authorized scope.
                  </p>
                </div>
              )}
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
                  Customer Product Service (RMA) Pipeline
                </h2>
                <Badge variant={scopeBadgeVariant(view.rmaScope)}>
                  {view.rmaCases
                    ? `${formatScopeLabel(view.rmaScope)} • ${view.rmaCases.releaseRatePct}% released`
                    : formatScopeLabel(view.rmaScope)}
                </Badge>
              </div>
              {view.rmaCases ? (
                <HorizontalDistributionChart
                  items={view.rmaCases.stageDistribution}
                  ariaLabel="Customer product service RMA pipeline stages"
                  emptyMessage="No customer RMA cases in your authorized scope."
                />
              ) : (
                <div className="flex items-start gap-2.5 rounded-lg border border-border-default bg-canvas p-4 text-xs text-text-secondary">
                  <Lock className="h-4 w-4 shrink-0 mt-0.5 text-text-secondary" aria-hidden="true" />
                  <p>
                    Restricted to Service Staff, Supervisors, and assigned Technicians. Customer products remain separate from company equipment.
                  </p>
                </div>
              )}
            </section>
          </div>
        </>
      ) : null}

      {/* Print-Only Blank External Approval & Signature Block */}
      <div className="hidden print:block mt-8 pt-6 border-t border-black text-xs text-black space-y-4">
        <div className="grid grid-cols-3 gap-6 pt-3">
          {["Prepared by:", "Reviewed by:", "Date:"].map((heading) => (
            <div key={heading}>
              <p className="font-semibold">{heading}</p>
              <p className="border-b border-black pt-6" aria-label={`${heading} blank line`} />
            </div>
          ))}
        </div>
        <p className="text-3xs">External approvals and physical signatures are completed offline outside the application.</p>
      </div>
    </div>
  );
};
