import React, { useState, useEffect, useCallback, useMemo } from "react";
import clsx from "clsx";
import {
  BarChart3, Clock, CheckCircle2, ShieldCheck, HardDrive,
  PackageCheck, Printer, RefreshCw, Download, AlertCircle, Lock, Layers,
} from "lucide-react";
import { Ticket } from "../../lib/types";
import { ApiError, formatApiError } from "../../lib/api-client";
import {
  AnalyticsBundle, AnalyticsWindow, buildAnalyticsCsv,
  computeOperationalAnalytics, DatasetState, fetchOperationalAnalytics,
} from "../../lib/analytics";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { DonutShareChart, HorizontalDistributionChart, VolumeTrendChart } from "./AnalyticsCharts";

export interface ExecutiveSummaryProps {
  initialTickets?: Ticket[];
  initialBundle?: AnalyticsBundle;
}

const WINDOW_OPTIONS: Array<{ value: AnalyticsWindow; label: string }> = [
  { value: "all", label: "All time" },
  { value: "7d", label: "7 days" },
  { value: "30d", label: "30 days" },
  { value: "90d", label: "90 days" },
];

function buildInitialBundle(initialBundle?: AnalyticsBundle, initialTickets?: Ticket[]): AnalyticsBundle | null {
  if (initialBundle) return initialBundle;
  if (!initialTickets) return null;
  return {
    tickets: initialTickets,
    ticketPages: 1,
    ticketsTruncated: false,
    unassigned: { status: "restricted" },
    assets: { status: "restricted" },
    rmaCases: { status: "restricted" },
    fetchedAt: new Date().toISOString(),
  };
}

function formatPrimaryError(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.status === 401) return "Your session expired. Please sign in again to view reports and analytics.";
    if (err.status === 403) return formatApiError(err, "You do not have permission to view this operational report.");
    return formatApiError(err, "Could not load operational analytics right now.");
  }
  return "Could not reach the server to load operational analytics.";
}

const KpiCard: React.FC<{
  label: string;
  icon: React.ReactNode;
  value?: React.ReactNode;
  subtitle?: string;
  restrictedState?: DatasetState<unknown>;
  restrictedHint?: string;
}> = ({ label, icon, value, subtitle, restrictedState, restrictedHint }) => (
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
    ) : restrictedState ? (
      <div className="mt-2 space-y-1">
        <Badge variant={restrictedState.status === "restricted" ? "neutral" : "danger"}>
          {restrictedState.status === "restricted" ? "Staff only" : "Unavailable"}
        </Badge>
        <span className="block text-3xs text-text-secondary">
          {restrictedState.status === "restricted" ? restrictedHint : "Failed to load"}
        </span>
      </div>
    ) : null}
  </div>
);

const DatasetNotice: React.FC<{ state: DatasetState<unknown>; restrictedMessage: string }> = ({
  state,
  restrictedMessage,
}) =>
  state.status === "restricted" ? (
    <div className="flex items-start gap-2.5 rounded-lg border border-border-default bg-canvas p-4 text-xs text-text-secondary">
      <Lock className="h-4 w-4 shrink-0 mt-0.5 text-text-secondary" aria-hidden="true" />
      <p>{restrictedMessage}</p>
    </div>
  ) : state.status === "error" ? (
    <div role="alert" className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger">
      <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
      <span>{state.message}</span>
    </div>
  ) : null;

export const ExecutiveSummary: React.FC<ExecutiveSummaryProps> = ({ initialTickets, initialBundle }) => {
  const seedBundle = useMemo(() => buildInitialBundle(initialBundle, initialTickets), [initialBundle, initialTickets]);
  const [bundle, setBundle] = useState<AnalyticsBundle | null>(seedBundle);
  const [selectedWindow, setSelectedWindow] = useState<AnalyticsWindow>("all");
  const [isLoading, setIsLoading] = useState(seedBundle === null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const loadAnalytics = useCallback(async (silent = false) => {
    if (!silent) {
      setIsLoading(true);
      setErrorMessage(null);
    }
    try {
      const next = await fetchOperationalAnalytics();
      setBundle(next);
      setErrorMessage(null);
    } catch (err) {
      if (!silent) {
        setBundle(null);
        setErrorMessage(formatPrimaryError(err));
      }
    } finally {
      if (!silent) setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadAnalytics();
  }, [loadAnalytics]);

  useAutoRefresh(() => loadAnalytics(true), { intervalMs: 60000, enabled: !isLoading });

  const analytics = useMemo(
    () => (bundle ? computeOperationalAnalytics(bundle, selectedWindow, errorMessage) : null),
    [bundle, selectedWindow, errorMessage]
  );

  const handleExportCsv = () => {
    if (!analytics) return;
    const generatedAt = new Date().toISOString();
    const csv = buildAnalyticsCsv(analytics, selectedWindow, generatedAt);
    const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = `goldtech-analytics-${selectedWindow}-${generatedAt.slice(0, 10)}.csv`;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  };

  const activeWindowLabel = WINDOW_OPTIONS.find((opt) => opt.value === selectedWindow)?.label ?? "All time";
  const lastSyncedLabel = bundle?.fetchedAt
    ? new Date(bundle.fetchedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
    : null;

  return (
    <div className="w-full space-y-5">
      {/* Print-Only Official Header */}
      <div className="hidden print:block border-b-2 border-black pb-3 text-center space-y-1">
        <h1 className="text-sm font-black uppercase tracking-widest text-black">
          Goldtech International Distributors, Inc.
        </h1>
        <p className="text-3xs uppercase tracking-wider text-black">
          Operational Reports &amp; Analytics ({activeWindowLabel}) &bull; Generated: {new Date().toLocaleString()}
        </p>
      </div>

      {/* Header Bar */}
      <div className="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between print:hidden">
        <div className="min-w-0">
          <div className="flex items-center gap-2">
            <BarChart3 className="h-5 w-5 text-brand-primary shrink-0" aria-hidden="true" />
            <h1 className="text-xl font-bold text-text-primary">Reports &amp; Analytics</h1>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            {bundle ? (
              <>
                Coverage: {bundle.tickets.length} support request{bundle.tickets.length === 1 ? "" : "s"}
                {bundle.ticketPages > 1 ? ` (${bundle.ticketPages} batches)` : ""}
                {bundle.ticketsTruncated ? "; bounded to latest batch limit" : ""}
                {lastSyncedLabel ? ` • Last synced ${lastSyncedLabel}` : ""}.
              </>
            ) : (
              "Live operational telemetry across support requests, equipment health, and customer service cases."
            )}
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div role="group" aria-label="Analytics time range" className="inline-flex rounded-lg border border-border-default bg-surface-pure p-0.5">
            {WINDOW_OPTIONS.map((opt) => (
              <button
                key={opt.value}
                type="button"
                aria-pressed={selectedWindow === opt.value}
                onClick={() => setSelectedWindow(opt.value)}
                className={clsx(
                  "rounded-md px-2.5 py-1 text-xs font-medium transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring",
                  selectedWindow === opt.value
                    ? "bg-brand-primary text-white"
                    : "text-text-secondary hover:bg-surface-secondary hover:text-text-primary"
                )}
              >
                {opt.label}
              </button>
            ))}
          </div>

          <Button variant="outline" size="sm" onClick={() => void loadAnalytics(false)} isLoading={isLoading} className="gap-1.5">
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Sync</span>
          </Button>
          <Button variant="outline" size="sm" onClick={handleExportCsv} disabled={!analytics} className="gap-1.5">
            <Download className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Export CSV</span>
          </Button>
          <Button variant="primary" size="sm" onClick={() => window.print()} disabled={!analytics} className="gap-1.5 bg-brand-primary">
            <Printer className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Print Report</span>
          </Button>
        </div>
      </div>

      {errorMessage ? (
        <div role="alert" className="rounded-xl border border-status-danger/30 bg-status-danger/10 p-5 text-xs text-status-danger space-y-3">
          <div className="flex items-start justify-between gap-3">
            <div className="flex items-start gap-2">
              <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
              <div>
                <p className="font-semibold">Operational Analytics Unavailable</p>
                <p className="mt-1">{errorMessage}</p>
              </div>
            </div>
            <Button variant="outline" size="sm" onClick={() => void loadAnalytics(false)}>
              Retry
            </Button>
          </div>
          <p className="text-3xs text-text-secondary">
            Metrics and charts are hidden while the server is unreachable or unauthorized so incomplete counts are never shown as live totals.
          </p>
        </div>
      ) : isLoading && !bundle ? (
        <div className="rounded-xl border border-border-default bg-surface-pure p-10 text-center">
          <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
          <p className="mt-2 text-xs text-text-secondary">Loading operational analytics...</p>
        </div>
      ) : analytics ? (
        <>
          {/* Responsive KPI Strip */}
          <div className="grid grid-cols-2 md:grid-cols-3 xl:grid-cols-6 gap-3">
            <KpiCard
              label="Total Requests"
              icon={<Layers className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={analytics.totalTickets}
              subtitle={analytics.unassignedCount !== null ? `${analytics.unassignedCount} unassigned open` : activeWindowLabel}
            />
            <KpiCard
              label="Active Backlog"
              icon={<Clock className="h-3.5 w-3.5 text-status-warning" aria-hidden="true" />}
              value={analytics.activeBacklog}
              subtitle="Open + Assigned + In Progress"
            />
            <KpiCard
              label="Resolution Rate"
              icon={<CheckCircle2 className="h-3.5 w-3.5 text-status-success" aria-hidden="true" />}
              value={`${analytics.resolutionRatePct}%`}
              subtitle={`${analytics.completedCount} resolved or closed`}
            />
            <KpiCard
              label="Verified Diagnoses"
              icon={<ShieldCheck className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={`${analytics.verifiedDiagnosisPct}%`}
              subtitle={`${analytics.verifiedDiagnosisCount} with verified record`}
            />
            <KpiCard
              label="Company Equipment"
              icon={<HardDrive className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={analytics.equipmentSummary?.totalAssets}
              subtitle={analytics.equipmentSummary ? `${analytics.equipmentSummary.serviceableRatePct}% serviceable` : undefined}
              restrictedState={analytics.equipmentState}
              restrictedHint="IT staff / asset admins"
            />
            <KpiCard
              label="Customer RMA Cases"
              icon={<PackageCheck className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />}
              value={analytics.rmaSummary?.totalCases}
              subtitle={analytics.rmaSummary ? `${analytics.rmaSummary.activeCases} active in service` : undefined}
              restrictedState={analytics.rmaState}
              restrictedHint="Service staff / supervisors"
            />
          </div>

          {/* Responsive Analytics Grid */}
          <div className="grid grid-cols-1 lg:grid-cols-12 gap-4">
            <section className="lg:col-span-8 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Support Request Volume Trend</h2>
                <Badge variant="info">{activeWindowLabel}</Badge>
              </div>
              <VolumeTrendChart buckets={analytics.volumeTrend} ariaLabel={`Support request volume trend for ${activeWindowLabel}`} />
            </section>

            <section className="lg:col-span-4 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Completion Share</h2>
              <DonutShareChart
                percentage={analytics.resolutionRatePct}
                primaryLabel="Completed (Resolved + Closed)"
                primaryCount={analytics.completedCount}
                secondaryLabel="Active Backlog"
                secondaryCount={analytics.activeBacklog}
                centerCaption="Completed"
                ariaLabel={`Completion share: ${analytics.resolutionRatePct}% completed`}
                tone="success"
              />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Support Status Distribution</h2>
              <HorizontalDistributionChart items={analytics.statusDistribution} ariaLabel="Support request status distribution" />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Intake Channel Mix</h2>
              <HorizontalDistributionChart items={analytics.channelDistribution} ariaLabel="Support request intake channel mix" />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Pending Work Bottlenecks</h2>
                <Badge variant="warning">{analytics.pendingTicketsCount} pending</Badge>
              </div>
              <HorizontalDistributionChart
                items={analytics.pendingReasonDistribution}
                ariaLabel="Pending work bottleneck distribution"
                emptyMessage="No pending reasons recorded for requests in this period."
              />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Department Workload</h2>
              <HorizontalDistributionChart
                items={analytics.departmentDistribution}
                ariaLabel="Department request workload distribution"
                emptyMessage="No department data recorded in this period."
              />
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Company Equipment Health &amp; Top Locations</h2>
                {analytics.equipmentSummary && <Badge variant="success">{analytics.equipmentSummary.assignedCustodyCount} assigned custody</Badge>}
              </div>
              {analytics.equipmentSummary ? (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                  <div className="space-y-2">
                    <h3 className="text-3xs font-bold uppercase tracking-wider text-text-secondary">Condition Breakdown</h3>
                    <HorizontalDistributionChart items={analytics.equipmentSummary.conditionDistribution} ariaLabel="Company equipment condition distribution" emptyMessage="No company equipment registered." />
                  </div>
                  <div className="space-y-2">
                    <h3 className="text-3xs font-bold uppercase tracking-wider text-text-secondary">Top Locations</h3>
                    <HorizontalDistributionChart items={analytics.equipmentSummary.topLocations} ariaLabel="Company equipment top locations" emptyMessage="No equipment locations recorded." />
                  </div>
                </div>
              ) : (
                <DatasetNotice
                  state={analytics.equipmentState}
                  restrictedMessage="Visible to authorized IT staff/asset admins. Support request analytics remain available above."
                />
              )}
            </section>

            <section className="lg:col-span-6 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
              <div className="flex items-center justify-between gap-2">
                <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">Customer Product Service (RMA) Pipeline</h2>
                {analytics.rmaSummary && <Badge variant="info">{analytics.rmaSummary.releaseRatePct}% released</Badge>}
              </div>
              {analytics.rmaSummary ? (
                <HorizontalDistributionChart
                  items={analytics.rmaSummary.stageDistribution}
                  ariaLabel="Customer product service RMA pipeline stages"
                  emptyMessage="No customer RMA cases in this period."
                />
              ) : (
                <DatasetNotice
                  state={analytics.rmaState}
                  restrictedMessage="Visible to authorized IT staff/asset admins and service staff. Customer products remain separate from company equipment."
                />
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
