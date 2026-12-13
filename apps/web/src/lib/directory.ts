import { ApiError, apiClient } from "./api-client";
import {
  CauseStatus,
  Diagnosis,
  DirectoryEntry,
  DirectoryPage,
  OutcomeStatus,
  PendingReason,
  TicketSource,
} from "./types";

export type DirectoryKind = "requesters" | "technicians";

export const MAX_DIRECTORY_QUERY_LENGTH = 120;
export const DEFAULT_DIRECTORY_LIMIT = 20;
export const LEGACY_UNKNOWN_STATUS = "LegacyUnknown" as const;
export const LEGACY_UNRECORDED_LABEL = "Not recorded (legacy)";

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
  CauseUnconfirmed: "Cause not confirmed",
  NotApplicable: "Not applicable (setup / maintenance)",
};

export const OUTCOME_STATUS_LABELS: Record<OutcomeStatus, string> = {
  VerifiedResolved: "Problem fixed",
  WorkaroundApplied: "Temporary workaround",
  NotReproduced: "Could not reproduce",
  Unresolved: "Still unresolved",
};

export function isExplicitDiagnosisVerification(
  diagnosis:
    | { causeStatus?: string | null; outcomeStatus?: string | null }
    | null
    | undefined
): boolean {
  if (!diagnosis) return false;
  const { causeStatus, outcomeStatus } = diagnosis;
  return (
    typeof causeStatus === "string" &&
    Object.prototype.hasOwnProperty.call(CAUSE_STATUS_LABELS, causeStatus) &&
    typeof outcomeStatus === "string" &&
    Object.prototype.hasOwnProperty.call(OUTCOME_STATUS_LABELS, outcomeStatus)
  );
}

export function formatCauseStatusLabel(causeStatus: string | null | undefined): string {
  if (!causeStatus) return LEGACY_UNRECORDED_LABEL;
  if (Object.prototype.hasOwnProperty.call(CAUSE_STATUS_LABELS, causeStatus)) {
    return CAUSE_STATUS_LABELS[causeStatus as CauseStatus];
  }
  return LEGACY_UNRECORDED_LABEL;
}

export function formatOutcomeStatusLabel(outcomeStatus: string | null | undefined): string {
  if (!outcomeStatus) return LEGACY_UNRECORDED_LABEL;
  if (Object.prototype.hasOwnProperty.call(OUTCOME_STATUS_LABELS, outcomeStatus)) {
    return OUTCOME_STATUS_LABELS[outcomeStatus as OutcomeStatus];
  }
  return LEGACY_UNRECORDED_LABEL;
}

export function formatPendingReasonLabel(pendingReason: string | null | undefined): string {
  if (!pendingReason) return "";
  if (Object.prototype.hasOwnProperty.call(PENDING_REASON_LABELS, pendingReason)) {
    return PENDING_REASON_LABELS[pendingReason as PendingReason];
  }
  return pendingReason;
}

export function formatDirectoryError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Could not load the account directory. Check your connection and try again.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to search accounts.";
  }
  if (err.status === 403) {
    return "You do not have permission to search this account directory.";
  }
  if (err.status === 400) {
    return "Search query could not be accepted. Try a shorter search term.";
  }
  if (err.status === 429) {
    return "Too many directory searches right now. Please wait a moment and try again.";
  }
  return "Could not load the account directory right now. Please try again.";
}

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
