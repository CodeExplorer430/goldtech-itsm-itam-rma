import { apiClient } from "./api-client";
import {
  CauseStatus,
  DirectoryEntry,
  DirectoryPage,
  OutcomeStatus,
  PendingReason,
  TicketSource,
} from "./types";

export type DirectoryKind = "requesters" | "technicians";

export const MAX_DIRECTORY_QUERY_LENGTH = 120;
export const DEFAULT_DIRECTORY_LIMIT = 20;

export const CHANNEL_LABELS: Record<TicketSource, string> = {
  Web: "Web",
  Phone: "Phone",
  VoIP: "VoIP",
  Viber: "Viber",
  WalkIn: "Walk-In",
};

export const PENDING_REASON_LABELS: Record<PendingReason, string> = {
  WaitingForParts: "Waiting for parts",
  WaitingForEmployee: "Waiting for employee",
  WaitingForExternalApproval: "Waiting for external approval",
  WaitingForVendor: "Waiting for vendor",
  FurtherCheckingNeeded: "Further checking needed",
};

export const CAUSE_STATUS_LABELS: Record<CauseStatus, string> = {
  ConfirmedCause: "Confirmed cause",
  CauseUnconfirmed: "Cause unconfirmed",
  NotApplicable: "Not applicable",
};

export const OUTCOME_STATUS_LABELS: Record<OutcomeStatus, string> = {
  VerifiedResolved: "Problem fixed",
  WorkaroundApplied: "Workaround applied",
  NotReproduced: "Not reproduced",
  Unresolved: "Unresolved",
};

export function formatDirectoryEntryLabel(entry: Pick<DirectoryEntry, "username" | "displayName">): string {
  const display = entry.displayName?.trim();
  return display ? `${display} (${entry.username})` : entry.username;
}

export function buildDirectorySearchUrl(
  kind: DirectoryKind,
  query: string,
  limit = DEFAULT_DIRECTORY_LIMIT
): string {
  const boundedLimit = Math.max(1, Math.min(25, Math.floor(limit)));
  const params = new URLSearchParams({ limit: String(boundedLimit) });
  const trimmed = query.trim().slice(0, MAX_DIRECTORY_QUERY_LENGTH);
  if (trimmed) {
    params.set("q", trimmed);
  }
  return `/api/v1/directory/${kind}?${params.toString()}`;
}

export async function fetchDirectoryEntries(
  kind: DirectoryKind,
  query: string,
  options: { limit?: number; signal?: AbortSignal } = {}
): Promise<DirectoryEntry[]> {
  const url = buildDirectorySearchUrl(kind, query, options.limit);
  const res = await apiClient<DirectoryPage>(url, {
    method: "GET",
    signal: options.signal,
  });
  return Array.isArray(res.data?.items) ? res.data.items : [];
}
