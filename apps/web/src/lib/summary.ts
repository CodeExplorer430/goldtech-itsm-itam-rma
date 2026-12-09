import { apiClient, ApiResponse } from "./api-client";
import { Ticket, TicketPage } from "./types";

export const MAX_SUMMARY_PAGES = 10;
export const SUMMARY_PAGE_SIZE = 100;

export interface BoundedTicketSummaryResult {
  tickets: Ticket[];
  pagesFetched: number;
  truncated: boolean;
}

export type TicketPageFetcher = (url: string) => Promise<ApiResponse<TicketPage>>;

export async function fetchBoundedTickets(
  fetcher: TicketPageFetcher = (url) => apiClient<TicketPage>(url),
  pageSize = SUMMARY_PAGE_SIZE,
  maxPages = MAX_SUMMARY_PAGES
): Promise<BoundedTicketSummaryResult> {
  const tickets: Ticket[] = [];
  let cursor: string | null = null;
  let pagesFetched = 0;
  let truncated = false;

  while (pagesFetched < maxPages) {
    const params = new URLSearchParams({ limit: String(pageSize) });
    if (cursor) {
      params.set("cursor", cursor);
    }

    const res = await fetcher(`/api/v1/tickets?${params.toString()}`);
    pagesFetched += 1;
    tickets.push(...(res.data.items || []));

    if (!res.data.nextCursor) {
      cursor = null;
      break;
    }

    cursor = res.data.nextCursor;
  }

  if (cursor) {
    truncated = true;
  }

  return { tickets, pagesFetched, truncated };
}

export interface SummaryMetrics {
  open: number;
  inProgress: number;
  resolved: number;
  closed: number;
  channels: {
    Web: number;
    Phone: number;
    Viber: number;
    WalkIn: number;
    VoIP: number;
  };
}

/**
 * Returns null when errorMessage is active so outages/401/403 never display fake zeros.
 */
export function computeSummaryMetrics(
  tickets: Ticket[],
  errorMessage: string | null
): SummaryMetrics | null {
  if (errorMessage) {
    return null;
  }

  return {
    open: tickets.filter((t) => t.status === "Open").length,
    inProgress: tickets.filter((t) => t.status === "InProgress" || t.status === "Assigned").length,
    resolved: tickets.filter((t) => t.status === "Resolved").length,
    closed: tickets.filter((t) => t.status === "Closed").length,
    channels: {
      Web: tickets.filter((t) => t.sourceChannel === "Web").length,
      Phone: tickets.filter((t) => t.sourceChannel === "Phone").length,
      Viber: tickets.filter((t) => t.sourceChannel === "Viber").length,
      WalkIn: tickets.filter((t) => t.sourceChannel === "WalkIn").length,
      VoIP: tickets.filter((t) => t.sourceChannel === "VoIP").length,
    },
  };
}
