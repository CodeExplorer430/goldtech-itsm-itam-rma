import { apiClient } from "./api-client";
import { AnalyticsBundle, DistributionItem, escapeCsvCell } from "./analytics";
import {
  AssetSummaryScope,
  OperationalSummary,
  RmaSummaryScope,
  Ticket,
  TicketSummaryScope,
} from "./types";

export const REPORTS_AUTO_REFRESH_INTERVAL_MS = 300_000;
const BASE_BACKOFF_MS = 30_000;
const MAX_BACKOFF_MS = 300_000;
const MAX_RETRY_AFTER_MS = 3_600_000;

export type AnySummaryScope = TicketSummaryScope | AssetSummaryScope | RmaSummaryScope;

const pct = (count: number, total: number): number =>
  total === 0 ? 0 : Math.round((count / total) * 100);

export async function fetchOperationalSummary(
  signal?: AbortSignal
): Promise<OperationalSummary> {
  const response = await apiClient<OperationalSummary>(
    "/api/v1/reports/operational-summary",
    { signal }
  );
  return response.data;
}

export function computeReportsBackoffMs(
  consecutiveErrors: number,
  retryAfterSeconds?: number
): number {
  const retryAfterMs =
    typeof retryAfterSeconds === "number" && Number.isFinite(retryAfterSeconds) && retryAfterSeconds > 0
      ? Math.min(retryAfterSeconds * 1000, MAX_RETRY_AFTER_MS)
      : 0;
  const exponent = Math.max(0, Math.min(consecutiveErrors - 1, 4));
  const exponentialMs = Math.min(BASE_BACKOFF_MS * 2 ** exponent, MAX_BACKOFF_MS);
  return Math.max(retryAfterMs, exponentialMs);
}

export function formatScopeLabel(scope: AnySummaryScope): string {
  switch (scope) {
    case "company":
      return "Company-wide";
    case "assigned":
      return "Assigned scope";
    case "personal":
      return "Personal scope";
    case "restricted":
      return "Staff only";
  }
}

export interface OperationalSummaryView {
  generatedAt: string;
  ticketScope: TicketSummaryScope;
  totalTickets: number;
  activeBacklog: number;
  completedCount: number;
  resolutionRatePct: number;
  pendingCount: number;
  unassignedCount: number | null;
  statusDistribution: DistributionItem[];
  assetScope: AssetSummaryScope;
  assets: {
    total: number;
    active: number;
    inRepair: number;
    retired: number;
    activeRatePct: number;
    assignedToCustodian: number;
    assignedToTechnician: number;
    breakdown: DistributionItem[];
  } | null;
  rmaScope: RmaSummaryScope;
  rmaCases: {
    total: number;
    activeCases: number;
    released: number;
    releaseRatePct: number;
    stageDistribution: DistributionItem[];
  } | null;
}

export function buildSummaryViewModel(summary: OperationalSummary): OperationalSummaryView {
  const t = summary.tickets;
  const activeBacklog = t.open + t.assigned + t.inProgress;
  const completedCount = t.resolved + t.closed;
  const statusDistribution: DistributionItem[] = [
    { key: "Open", label: "Open", count: t.open, percent: pct(t.open, t.total), tone: "brand" },
    { key: "Assigned", label: "Assigned", count: t.assigned, percent: pct(t.assigned, t.total), tone: "warning" },
    { key: "InProgress", label: "In Progress", count: t.inProgress, percent: pct(t.inProgress, t.total), tone: "warning" },
    { key: "Resolved", label: "Resolved", count: t.resolved, percent: pct(t.resolved, t.total), tone: "success" },
    { key: "Closed", label: "Closed", count: t.closed, percent: pct(t.closed, t.total), tone: "neutral" },
  ];

  const a = summary.assets;
  const assets =
    a.scope === "company" && a.total !== null
      ? {
          total: a.total,
          active: a.active ?? 0,
          inRepair: a.inRepair ?? 0,
          retired: a.retired ?? 0,
          activeRatePct: pct(a.active ?? 0, a.total),
          assignedToCustodian: a.assignedToCustodian ?? 0,
          assignedToTechnician: a.assignedToTechnician ?? 0,
          breakdown: [
            { key: "Active", label: "Active / Serviceable", count: a.active ?? 0, percent: pct(a.active ?? 0, a.total), tone: "success" as const },
            { key: "InRepair", label: "In Repair / Maintenance", count: a.inRepair ?? 0, percent: pct(a.inRepair ?? 0, a.total), tone: "warning" as const },
            { key: "Retired", label: "Retired / Unserviceable", count: a.retired ?? 0, percent: pct(a.retired ?? 0, a.total), tone: "danger" as const },
          ],
        }
      : null;

  const r = summary.rmaCases;
  const rmaCases =
    r.scope !== "restricted" && r.total !== null
      ? {
          total: r.total,
          activeCases: r.total - (r.released ?? 0),
          released: r.released ?? 0,
          releaseRatePct: pct(r.released ?? 0, r.total),
          stageDistribution: [
            { key: "Received", label: "Received", count: r.received ?? 0, percent: pct(r.received ?? 0, r.total), tone: "brand" as const },
            { key: "Assigned", label: "Assigned", count: r.assigned ?? 0, percent: pct(r.assigned ?? 0, r.total), tone: "warning" as const },
            { key: "Assessing", label: "Assessing", count: r.assessing ?? 0, percent: pct(r.assessing ?? 0, r.total), tone: "warning" as const },
            { key: "Assessed", label: "Assessed", count: r.assessed ?? 0, percent: pct(r.assessed ?? 0, r.total), tone: "success" as const },
            { key: "Released", label: "Released", count: r.released ?? 0, percent: pct(r.released ?? 0, r.total), tone: "neutral" as const },
          ],
        }
      : null;

  return {
    generatedAt: summary.generatedAt,
    ticketScope: t.scope,
    totalTickets: t.total,
    activeBacklog,
    completedCount,
    resolutionRatePct: pct(completedCount, t.total),
    pendingCount: t.pending,
    unassignedCount: t.unassigned,
    statusDistribution,
    assetScope: a.scope,
    assets,
    rmaScope: r.scope,
    rmaCases,
  };
}

export function buildSummaryCsv(summary: OperationalSummary): string {
  const view = buildSummaryViewModel(summary);
  const row = (cells: unknown[]) => cells.map(escapeCsvCell).join(",");
  const rows: string[] = [
    row(["Goldtech Operational Reports & Analytics"]),
    row(["Generated At", summary.generatedAt]),
    "",
    row(["Section", "Scope", "Metric", "Count", "Share"]),
    row(["Tickets", formatScopeLabel(view.ticketScope), "Total Support Requests", view.totalTickets, "100%"]),
    row(["Tickets", formatScopeLabel(view.ticketScope), "Active Backlog", view.activeBacklog, `${pct(view.activeBacklog, view.totalTickets)}%`]),
    row(["Tickets", formatScopeLabel(view.ticketScope), "Completed (Resolved + Closed)", view.completedCount, `${view.resolutionRatePct}%`]),
    row(["Tickets", formatScopeLabel(view.ticketScope), "Pending Work", view.pendingCount, `${pct(view.pendingCount, view.totalTickets)}%`]),
    row(["Tickets", formatScopeLabel(view.ticketScope), "Unassigned Open Queue", view.unassignedCount ?? "Restricted", ""]),
  ];

  for (const item of view.statusDistribution) {
    rows.push(row(["Ticket Status", formatScopeLabel(view.ticketScope), item.label, item.count, `${item.percent}%`]));
  }

  if (view.assets) {
    rows.push(row(["Company Equipment", formatScopeLabel(view.assetScope), "Total Equipment", view.assets.total, "100%"]));
    rows.push(row(["Company Equipment", formatScopeLabel(view.assetScope), "Assigned to Custodian", view.assets.assignedToCustodian, `${pct(view.assets.assignedToCustodian, view.assets.total)}%`]));
    rows.push(row(["Company Equipment", formatScopeLabel(view.assetScope), "Assigned to Technician", view.assets.assignedToTechnician, `${pct(view.assets.assignedToTechnician, view.assets.total)}%`]));
    for (const item of view.assets.breakdown) {
      rows.push(row(["Company Equipment", formatScopeLabel(view.assetScope), item.label, item.count, `${item.percent}%`]));
    }
  } else {
    rows.push(row(["Company Equipment", formatScopeLabel(view.assetScope), "Restricted", "Restricted", ""]));
  }

  if (view.rmaCases) {
    rows.push(row(["Customer RMA", formatScopeLabel(view.rmaScope), "Total Cases", view.rmaCases.total, "100%"]));
    for (const item of view.rmaCases.stageDistribution) {
      rows.push(row(["Customer RMA", formatScopeLabel(view.rmaScope), item.label, item.count, `${item.percent}%`]));
    }
  } else {
    rows.push(row(["Customer RMA", formatScopeLabel(view.rmaScope), "Restricted", "Restricted", ""]));
  }

  return rows.join("\n");
}

/**
 * Adapts legacy seed test props (`initialBundle` or `initialTickets`) into the
 * server-scoped `OperationalSummary` contract without triggering any network calls.
 */
export function adaptSeedToSummary(
  initialSummary?: OperationalSummary,
  initialBundle?: AnalyticsBundle,
  initialTickets?: Ticket[]
): OperationalSummary | null {
  if (initialSummary) return initialSummary;
  const tickets = initialBundle?.tickets ?? initialTickets;
  if (!tickets) return null;

  const countStatus = (status: Ticket["status"]) =>
    tickets.filter((item) => item.status === status).length;

  const assetsOk = initialBundle?.assets.status === "ok" ? initialBundle.assets.items : null;
  const rmaOk = initialBundle?.rmaCases.status === "ok" ? initialBundle.rmaCases.items : null;

  const activeAssets = assetsOk
    ? assetsOk.filter((a) => !/(repair|retired|disposed|unserviceable|broken|damaged)/i.test(a.condition)).length
    : null;
  const inRepairAssets = assetsOk
    ? assetsOk.filter((a) => /(repair|maintenance)/i.test(a.condition)).length
    : null;
  const retiredAssets = assetsOk && activeAssets !== null && inRepairAssets !== null
    ? Math.max(0, assetsOk.length - activeAssets - inRepairAssets)
    : null;

  return {
    generatedAt: initialBundle?.fetchedAt ?? new Date().toISOString(),
    tickets: {
      scope: initialBundle?.unassigned.status === "ok" ? "company" : "personal",
      total: tickets.length,
      open: countStatus("Open"),
      assigned: countStatus("Assigned"),
      inProgress: countStatus("InProgress"),
      pending: tickets.filter((item) => Boolean(item.pendingReason)).length,
      resolved: countStatus("Resolved"),
      closed: countStatus("Closed"),
      unassigned:
        initialBundle?.unassigned.status === "ok"
          ? initialBundle.unassigned.items.length
          : null,
    },
    assets: assetsOk
      ? {
          scope: "company",
          total: assetsOk.length,
          active: activeAssets,
          inRepair: inRepairAssets,
          retired: retiredAssets,
          assignedToCustodian: assetsOk.filter((a) => Boolean(a.custodianId)).length,
          assignedToTechnician: assetsOk.filter((a) => Boolean(a.technicianId)).length,
        }
      : {
          scope: "restricted",
          total: null,
          active: null,
          inRepair: null,
          retired: null,
          assignedToCustodian: null,
          assignedToTechnician: null,
        },
    rmaCases: rmaOk
      ? {
          scope: "company",
          total: rmaOk.length,
          received: rmaOk.filter((c) => c.case.status === "Received").length,
          assigned: rmaOk.filter((c) => c.case.status === "Assigned").length,
          assessing: rmaOk.filter((c) => c.case.status === "Assessing").length,
          assessed: rmaOk.filter((c) => c.case.status === "Assessed").length,
          released: rmaOk.filter((c) => c.case.status === "Released").length,
        }
      : {
          scope: "restricted",
          total: null,
          received: null,
          assigned: null,
          assessing: null,
          assessed: null,
          released: null,
        },
  };
}
