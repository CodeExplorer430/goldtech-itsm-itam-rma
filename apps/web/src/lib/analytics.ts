import { apiClient, ApiError, ApiResponse, formatApiError } from "./api-client";
import { CHANNEL_LABELS, formatPendingReasonLabel } from "./directory";
import { fetchBoundedTickets, MAX_SUMMARY_PAGES, SUMMARY_PAGE_SIZE } from "./summary";
import {
  AssetPage, AssetView, CaseDto, CasePage, ProductServiceStatus,
  Ticket, TicketSource, TicketStatus, UnassignedTicketPage, UnassignedTicketSummary,
} from "./types";

export type AnalyticsWindow = "all" | "7d" | "30d" | "90d";
export type DistributionTone = "brand" | "success" | "warning" | "danger" | "neutral";
export type UnassignedTicketRecord = Ticket | UnassignedTicketSummary;

export type DatasetState<T> =
  | { status: "ok"; items: T[]; pagesFetched: number; truncated: boolean }
  | { status: "restricted" }
  | { status: "error"; message: string };

export interface AnalyticsBundle {
  tickets: Ticket[];
  ticketPages: number;
  ticketsTruncated: boolean;
  unassigned: DatasetState<UnassignedTicketRecord>;
  assets: DatasetState<AssetView>;
  rmaCases: DatasetState<CaseDto>;
  fetchedAt: string;
}

export interface DistributionItem { key: string; label: string; count: number; percent: number; tone?: DistributionTone }
export interface TrendBucket { key: string; label: string; count: number }
export interface EquipmentAnalyticsSummary {
  totalAssets: number; serviceableCount: number; serviceableRatePct: number; assignedCustodyCount: number;
  conditionDistribution: DistributionItem[]; topLocations: DistributionItem[];
}
export interface RmaAnalyticsSummary {
  totalCases: number; activeCases: number; releasedCases: number; releaseRatePct: number; stageDistribution: DistributionItem[];
}

export interface OperationalAnalytics {
  window: AnalyticsWindow;
  totalTickets: number;
  openCount: number;
  assignedCount: number;
  inProgressCount: number;
  activeBacklog: number;
  resolvedCount: number;
  closedCount: number;
  completedCount: number;
  resolutionRatePct: number;
  verifiedDiagnosisCount: number;
  verifiedDiagnosisPct: number;
  pendingTicketsCount: number;
  unassignedCount: number | null;
  volumeTrend: TrendBucket[];
  statusDistribution: DistributionItem[];
  channelDistribution: DistributionItem[];
  pendingReasonDistribution: DistributionItem[];
  departmentDistribution: DistributionItem[];
  equipmentSummary: EquipmentAnalyticsSummary | null;
  equipmentState: DatasetState<AssetView>;
  rmaSummary: RmaAnalyticsSummary | null;
  rmaState: DatasetState<CaseDto>;
  unassignedState: DatasetState<UnassignedTicketRecord>;
}

export const ANALYTICS_MAX_PAGES = MAX_SUMMARY_PAGES;
export const ANALYTICS_PAGE_SIZE = SUMMARY_PAGE_SIZE;

const MS_PER_DAY = 86_400_000;
const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
const BAD_COND = ["unserviceable", "non-serviceable", "damaged", "broken", "faulty", "defective", "repair", "retired", "disposed", "condemned", "poor"];
const GOOD_COND = ["good", "serviceable", "operational", "working", "new", "excellent", "fair"];

const STATUS_META: Array<[TicketStatus, string, DistributionTone]> = [
  ["Open", "Open", "brand"], ["Assigned", "Assigned", "warning"], ["InProgress", "In Progress", "warning"],
  ["Resolved", "Resolved", "success"], ["Closed", "Closed", "neutral"],
];
const CHANNEL_META: Array<[TicketSource, DistributionTone]> = [
  ["Web", "brand"], ["WalkIn", "success"], ["Phone", "warning"], ["VoIP", "neutral"], ["Viber", "brand"],
];
const RMA_STAGES: Array<[ProductServiceStatus, DistributionTone]> = [
  ["Received", "brand"], ["Assigned", "warning"], ["Assessing", "warning"], ["Assessed", "success"], ["Released", "neutral"],
];

interface CursorPage<TItem, TCursor extends string | number> {
  items: TItem[];
  nextCursor: TCursor | null;
}

const pct = (count: number, total: number): number => (total === 0 ? 0 : Math.round((count / total) * 100));
const shortUtcDate = (ms: number): string => {
  const d = new Date(ms);
  return `${MONTHS[d.getUTCMonth()]} ${d.getUTCDate()}`;
};
const inc = <K,>(map: Map<K, number>, key: K) => map.set(key, (map.get(key) ?? 0) + 1);

async function fetchOptionalDataset<TItem, TCursor extends string | number>(
  basePath: string,
  cursorParam: "cursor" | "after",
  fallbackError: string,
  fetcher: (url: string) => Promise<ApiResponse<CursorPage<TItem, TCursor>>>
): Promise<DatasetState<TItem>> {
  const items: TItem[] = [];
  let cursor: TCursor | null = null;
  let pagesFetched = 0;
  try {
    while (pagesFetched < ANALYTICS_MAX_PAGES) {
      const params = new URLSearchParams({ limit: String(ANALYTICS_PAGE_SIZE) });
      if (cursor !== null && cursor !== "") params.set(cursorParam, String(cursor));
      const res = await fetcher(`${basePath}?${params.toString()}`);
      pagesFetched += 1;
      items.push(...(res.data.items || []));
      if (res.data.nextCursor === null || res.data.nextCursor === undefined || res.data.nextCursor === "") {
        cursor = null;
        break;
      }
      cursor = res.data.nextCursor;
    }
    return { status: "ok", items, pagesFetched, truncated: cursor !== null };
  } catch (err) {
    if (err instanceof ApiError && err.status === 403) return { status: "restricted" };
    return { status: "error", message: formatApiError(err, fallbackError) };
  }
}

export async function fetchOperationalAnalytics(): Promise<AnalyticsBundle> {
  const [ticketResult, unassigned, assets, rmaCases] = await Promise.all([
    fetchBoundedTickets(),
    fetchOptionalDataset<UnassignedTicketSummary, string>("/api/v1/tickets/unassigned", "cursor", "Could not load unassigned queue metrics.", (u) => apiClient<UnassignedTicketPage>(u)),
    fetchOptionalDataset<AssetView, string>("/api/v1/assets", "after", "Could not load company equipment metrics.", (u) => apiClient<AssetPage>(u)),
    fetchOptionalDataset<CaseDto, number>("/api/v1/product-service-cases", "after", "Could not load customer product service metrics.", (u) => apiClient<CasePage>(u)),
  ]);
  return {
    tickets: ticketResult.tickets,
    ticketPages: ticketResult.pagesFetched,
    ticketsTruncated: ticketResult.truncated,
    unassigned,
    assets,
    rmaCases,
    fetchedAt: new Date().toISOString(),
  };
}

export function filterByWindow<T extends { createdAt?: string | null }>(
  items: T[],
  window: AnalyticsWindow,
  now: Date = new Date()
): T[] {
  const days = window === "7d" ? 7 : window === "30d" ? 30 : window === "90d" ? 90 : null;
  if (days === null) return items;
  const cutoff = now.getTime() - days * MS_PER_DAY;
  return items.filter((item) => {
    const ts = item.createdAt ? Date.parse(item.createdAt) : Number.NaN;
    return !Number.isNaN(ts) && ts >= cutoff;
  });
}

function fillTrendBuckets(timestamps: number[], startMs: number, spanMs: number, count: number, prefix: string): TrendBucket[] {
  const step = spanMs / count;
  const buckets: TrendBucket[] = Array.from({ length: count }, (_, i) => ({
    key: `${prefix}-${i}`,
    label: shortUtcDate(startMs + i * step),
    count: 0,
  }));
  for (const ts of timestamps) {
    if (ts >= startMs) buckets[Math.min(count - 1, Math.max(0, Math.floor((ts - startMs) / step)))].count += 1;
  }
  return buckets;
}

function buildTrendBuckets(tickets: Ticket[], window: AnalyticsWindow, now: Date): TrendBucket[] {
  const timestamps = tickets.map((t) => Date.parse(t.createdAt)).filter((ts) => !Number.isNaN(ts));
  if (window === "all") {
    if (timestamps.length === 0) return [];
    const minTs = Math.min(...timestamps);
    const spanMs = Math.max(MS_PER_DAY, Math.max(...timestamps) - minTs + 1);
    return fillTrendBuckets(timestamps, minTs, spanMs, Math.min(10, Math.max(1, Math.ceil(spanMs / MS_PER_DAY))), "all");
  }
  const endUtcDay = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate()) + MS_PER_DAY;
  const cfg = window === "7d" ? { days: 7, count: 7 } : window === "30d" ? { days: 30, count: 10 } : { days: 90, count: 12 };
  return fillTrendBuckets(timestamps, endUtcDay - cfg.days * MS_PER_DAY, cfg.days * MS_PER_DAY, cfg.count, window);
}

const isServiceable = (condition: string): boolean => {
  const lower = condition.trim().toLowerCase();
  return !BAD_COND.some((t) => lower.includes(t)) && GOOD_COND.some((t) => lower.includes(t));
};

const conditionTone = (condition: string): DistributionTone => {
  if (isServiceable(condition)) return "success";
  const lower = condition.trim().toLowerCase();
  if (lower.includes("repair") || lower.includes("warn") || lower.includes("maintenance")) return "warning";
  if (lower.includes("unservice") || lower.includes("damag") || lower.includes("fault") || lower.includes("poor") || lower.includes("broken")) return "danger";
  return "neutral";
};

function rankDistribution(
  counts: Map<string, number>,
  total: number,
  options: { limit?: number; labelFn?: (k: string) => string; toneFn?: (k: string) => DistributionTone } = {}
): DistributionItem[] {
  const sorted = Array.from(counts.entries()).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
  return (options.limit ? sorted.slice(0, options.limit) : sorted).map(([key, count]) => ({
    key,
    label: options.labelFn ? options.labelFn(key) : key,
    count,
    percent: pct(count, total),
    tone: options.toneFn ? options.toneFn(key) : "brand",
  }));
}

function computeEquipmentSummary(assets: AssetView[]): EquipmentAnalyticsSummary {
  const condCounts = new Map<string, number>();
  const locCounts = new Map<string, number>();
  let serviceableCount = 0;
  let assignedCustodyCount = 0;
  for (const a of assets) {
    const cond = a.condition?.trim() || "Unspecified";
    inc(condCounts, cond);
    inc(locCounts, a.location?.trim() || "Unspecified");
    if (isServiceable(cond)) serviceableCount += 1;
    if (a.custodianId) assignedCustodyCount += 1;
  }
  return {
    totalAssets: assets.length,
    serviceableCount,
    serviceableRatePct: pct(serviceableCount, assets.length),
    assignedCustodyCount,
    conditionDistribution: rankDistribution(condCounts, assets.length, { toneFn: conditionTone }),
    topLocations: rankDistribution(locCounts, assets.length, { limit: 6, toneFn: (k) => (k === "Unspecified" ? "neutral" : "brand") }),
  };
}

function computeRmaSummary(cases: CaseDto[], window: AnalyticsWindow, now: Date): RmaAnalyticsSummary {
  const filtered = filterByWindow(cases.map((c) => ({ ...c, createdAt: c.case.receivedAt })), window, now);
  const stageCounts = new Map<ProductServiceStatus, number>();
  for (const item of filtered) inc(stageCounts, item.case.status);
  const releasedCases = stageCounts.get("Released") ?? 0;
  return {
    totalCases: filtered.length,
    activeCases: filtered.length - releasedCases,
    releasedCases,
    releaseRatePct: pct(releasedCases, filtered.length),
    stageDistribution: RMA_STAGES.map(([key, tone]) => ({
      key, label: key, count: stageCounts.get(key) ?? 0, percent: pct(stageCounts.get(key) ?? 0, filtered.length), tone,
    })),
  };
}

export function computeOperationalAnalytics(
  bundle: AnalyticsBundle,
  window: AnalyticsWindow,
  errorMessage: string | null,
  now: Date = new Date()
): OperationalAnalytics | null {
  if (errorMessage) return null;
  const tickets = filterByWindow(bundle.tickets, window, now);
  const totalTickets = tickets.length;
  const statusCounts = new Map<TicketStatus, number>();
  const channelCounts = new Map<TicketSource, number>();
  const pendingCounts = new Map<string, number>();
  const deptCounts = new Map<string, number>();
  let verifiedDiagnosisCount = 0;
  let pendingTicketsCount = 0;

  for (const t of tickets) {
    inc(statusCounts, t.status);
    inc(channelCounts, t.sourceChannel);
    if (t.verifiedDiagnosisId) verifiedDiagnosisCount += 1;
    if (t.pendingReason) { pendingTicketsCount += 1; inc(pendingCounts, t.pendingReason); }
    inc(deptCounts, t.department?.trim() || "Unspecified");
  }

  const openCount = statusCounts.get("Open") ?? 0;
  const assignedCount = statusCounts.get("Assigned") ?? 0;
  const inProgressCount = statusCounts.get("InProgress") ?? 0;
  const resolvedCount = statusCounts.get("Resolved") ?? 0;
  const closedCount = statusCounts.get("Closed") ?? 0;
  const activeBacklog = openCount + assignedCount + inProgressCount;
  const completedCount = resolvedCount + closedCount;

  return {
    window, totalTickets, openCount, assignedCount, inProgressCount, activeBacklog,
    resolvedCount, closedCount, completedCount,
    resolutionRatePct: pct(completedCount, totalTickets),
    verifiedDiagnosisCount,
    verifiedDiagnosisPct: pct(verifiedDiagnosisCount, totalTickets),
    pendingTicketsCount,
    unassignedCount: bundle.unassigned.status === "ok"
      ? filterByWindow(bundle.unassigned.items, window, now).length
      : tickets.filter((t) => t.status === "Open" && !t.technicianId).length,
    volumeTrend: buildTrendBuckets(tickets, window, now),
    statusDistribution: STATUS_META.map(([key, label, tone]) => ({ key, label, count: statusCounts.get(key) ?? 0, percent: pct(statusCounts.get(key) ?? 0, totalTickets), tone })),
    channelDistribution: CHANNEL_META.map(([key, tone]) => ({ key, label: CHANNEL_LABELS[key] ?? key, count: channelCounts.get(key) ?? 0, percent: pct(channelCounts.get(key) ?? 0, totalTickets), tone })),
    pendingReasonDistribution: rankDistribution(pendingCounts, pendingTicketsCount, { labelFn: formatPendingReasonLabel, toneFn: () => "warning" }),
    departmentDistribution: rankDistribution(deptCounts, totalTickets, { limit: 8, toneFn: (k) => (k === "Unspecified" ? "neutral" : "brand") }),
    equipmentSummary: bundle.assets.status === "ok" ? computeEquipmentSummary(bundle.assets.items) : null,
    equipmentState: bundle.assets,
    rmaSummary: bundle.rmaCases.status === "ok" ? computeRmaSummary(bundle.rmaCases.items, window, now) : null,
    rmaState: bundle.rmaCases,
    unassignedState: bundle.unassigned,
  };
}

export function escapeCsvCell(value: unknown): string {
  if (value === null || value === undefined) return "";
  let str = String(value);
  if (typeof value === "string" && /^[\s]*[=+\-@\t\r]/.test(str)) str = `'${str}`;
  return /[",\r\n]/.test(str) ? `"${str.replace(/"/g, '""')}"` : str;
}

const csvRow = (cells: unknown[]): string => cells.map(escapeCsvCell).join(",");

export function buildAnalyticsCsv(analytics: OperationalAnalytics, window: AnalyticsWindow, generatedAt: string): string {
  const rows: string[] = [
    csvRow(["Goldtech Operational Reports & Analytics"]),
    csvRow(["Time Window", window]),
    csvRow(["Generated At", generatedAt]),
    "",
    csvRow(["Section", "Metric", "Count", "Percent"]),
    csvRow(["Summary KPIs", "Total Support Requests", analytics.totalTickets, "100%"]),
    csvRow(["Summary KPIs", "Active Backlog", analytics.activeBacklog, `${pct(analytics.activeBacklog, analytics.totalTickets)}%`]),
    csvRow(["Summary KPIs", "Completed (Resolved + Closed)", analytics.completedCount, `${analytics.resolutionRatePct}%`]),
    csvRow(["Summary KPIs", "Verified Diagnoses", analytics.verifiedDiagnosisCount, `${analytics.verifiedDiagnosisPct}%`]),
    csvRow(["Summary KPIs", "Pending Work Tickets", analytics.pendingTicketsCount, `${pct(analytics.pendingTicketsCount, analytics.totalTickets)}%`]),
    csvRow(["Summary KPIs", "Unassigned Open Queue", analytics.unassignedCount ?? "Restricted", ""]),
  ];
  const appendDist = (section: string, items: DistributionItem[]) => {
    rows.push("", csvRow([section, "Category", "Count", "Share"]));
    if (items.length === 0) rows.push(csvRow([section, "None", 0, "0%"]));
    else for (const item of items) rows.push(csvRow([section, item.label, item.count, `${item.percent}%`]));
  };
  appendDist("Support Status Breakdown", analytics.statusDistribution);
  appendDist("Intake Channels", analytics.channelDistribution);
  appendDist("Pending Bottlenecks", analytics.pendingReasonDistribution);
  appendDist("Department Volume", analytics.departmentDistribution);
  if (analytics.equipmentSummary) {
    appendDist("Equipment Conditions", analytics.equipmentSummary.conditionDistribution);
    appendDist("Equipment Top Locations", analytics.equipmentSummary.topLocations);
  }
  if (analytics.rmaSummary) appendDist("Customer Product RMA Stages", analytics.rmaSummary.stageDistribution);
  return rows.join("\n");
}
