import { ApiError } from "../../lib/api-client";
import { Diagnosis, Ticket, TicketEvent, TicketStatus, UserSession } from "../../lib/types";

export type TicketBadgeVariant = "default" | "info" | "warning" | "success" | "neutral";

export const TICKET_STATUS_BADGES: Record<
  TicketStatus,
  { variant: TicketBadgeVariant; label: string }
> = {
  Open: { variant: "info", label: "Open" },
  Assigned: { variant: "warning", label: "Assigned" },
  InProgress: { variant: "warning", label: "In Progress" },
  Resolved: { variant: "success", label: "Resolved" },
  Closed: { variant: "neutral", label: "Closed" },
};

export function getTicketStatusBadgeMeta(status: TicketStatus): {
  variant: TicketBadgeVariant;
  label: string;
} {
  return TICKET_STATUS_BADGES[status] ?? { variant: "default", label: status };
}

export function formatTicketFindings(findings: Ticket["findings"]): string {
  if (Array.isArray(findings)) {
    return findings
      .map((entry) => entry.trim())
      .filter(Boolean)
      .join("\n");
  }
  return typeof findings === "string" ? findings.trim() : "";
}

export function isValidDiagnosisPayload(diagnosis: unknown): diagnosis is Diagnosis {
  if (!diagnosis || typeof diagnosis !== "object") return false;
  const candidate = diagnosis as Partial<Diagnosis>;
  return (
    typeof candidate.id === "string" &&
    candidate.id.trim().length > 0 &&
    typeof candidate.text === "string" &&
    candidate.text.trim().length > 0
  );
}

/**
 * Matches backend TicketEndpoints.CanReadTechnical:
 * Supervisors see technical data for all visible tickets; Technicians see technical
 * data ONLY for tickets assigned to them; Requesters and unassigned Technicians do not.
 */
export function canReadTicketTechnical(
  session: Pick<UserSession, "id" | "roles"> | null | undefined,
  ticket: Pick<Ticket, "technicianId"> | null | undefined
): boolean {
  if (!session || !Array.isArray(session.roles)) return false;
  if (session.roles.includes("Supervisor")) return true;
  if (!ticket) return false;
  return (
    session.roles.includes("Technician") &&
    Boolean(ticket.technicianId) &&
    ticket.technicianId === session.id
  );
}

/**
 * Matches backend TicketEndpoints start/worklogs/resolve authorization:
 * only the assigned Technician can invoke technician workflow actions.
 */
export function canPerformTechnicianActions(
  session: Pick<UserSession, "id" | "roles"> | null | undefined,
  ticket: Pick<Ticket, "technicianId"> | null | undefined
): boolean {
  if (!session || !ticket || !Array.isArray(session.roles)) return false;
  return (
    session.roles.includes("Technician") &&
    Boolean(ticket.technicianId) &&
    ticket.technicianId === session.id
  );
}

export function getTicketEventDisplay(
  event: Pick<TicketEvent, "text">,
  canReadTechnical: boolean
): { isPlaceholder: boolean; displayText: string } {
  if (event.text == null) {
    return {
      isPlaceholder: true,
      displayText: canReadTechnical
        ? "No event details recorded."
        : "Technical text withheld per requester privacy policy",
    };
  }
  if (event.text.trim().length > 0) {
    return {
      isPlaceholder: false,
      displayText: event.text,
    };
  }
  return {
    isPlaceholder: true,
    displayText: "No event details recorded.",
  };
}

export function getVisibleTechnicalSummary(
  ticket: Pick<Ticket, "findings" | "verifiedDiagnosisId"> | null | undefined,
  diagnosis: Diagnosis | null,
  canReadTechnical: boolean
): { visible: boolean; findingsText: string; diagnosis: Diagnosis | null } {
  if (!ticket || !canReadTechnical) {
    return {
      visible: false,
      findingsText: "",
      diagnosis: null,
    };
  }
  return {
    visible: true,
    findingsText: formatTicketFindings(ticket.findings),
    diagnosis: ticket.verifiedDiagnosisId && isValidDiagnosisPayload(diagnosis) ? diagnosis : null,
  };
}

export function formatTicketLoadError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Could not load this support request. Check your connection and try again.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to view this support request.";
  }
  if (err.status === 403 || err.status === 404) {
    return "This support request does not exist or is not accessible to your account.";
  }
  return "Could not load this support request right now. Please try again.";
}

export function formatUnassignedQueueError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Could not load the unassigned queue. Check your connection and try again.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to view the unassigned queue.";
  }
  if (err.status === 403) {
    return "You do not have permission to view the unassigned queue.";
  }
  return "Could not load the unassigned queue right now. Please try again.";
}

export function isClaimStaleItemError(err: unknown): boolean {
  if (!(err instanceof ApiError)) return false;
  if (err.status === 404) return true;
  return (
    err.status === 409 &&
    (err.code === "already_assigned" || err.code === "invalid_transition")
  );
}

export function formatClaimCommandError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Could not claim this support request. Check your connection and try again.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to claim support requests.";
  }
  if (err.status === 403) {
    return "You do not have permission to claim support requests.";
  }
  if (err.status === 404) {
    return "This support request is no longer available to claim. Refresh the queue to see current open requests.";
  }
  if (err.status === 409) {
    if (err.code === "already_assigned") {
      return "This support request was already claimed or assigned to another technician. Refresh the queue to see current open requests.";
    }
    if (err.code === "invalid_transition") {
      return "This support request is no longer open for claiming. Refresh the queue to see current open requests.";
    }
    if (err.code === "idempotency_mismatch") {
      return "This claim conflicted with a previous submission. Refresh the queue and try again.";
    }
    return "This support request could not be claimed due to a concurrent update. Refresh the queue and try again.";
  }
  if (err.status === 412) {
    return "This support request was updated before your claim completed. Refresh the queue and try again.";
  }
  if (err.status === 428) {
    return "The request version could not be verified. Refresh the queue and try again.";
  }
  if (err.status === 429) {
    return "Too many claim requests right now. Please wait a moment and try again.";
  }
  return "Could not claim this support request right now. Please try again.";
}

export function formatTicketCommandError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Request failed. Please check your connection and try again.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to continue. Your unsaved text was kept.";
  }
  if (err.status === 403) {
    if (err.code === "assignment_forbidden") {
      return "Only supervisors can assign or hand over support requests. Your unsaved text was kept.";
    }
    if (err.code === "claim_forbidden") {
      return "Only technicians can claim support requests.";
    }
    if (err.code === "technician_required") {
      return "Only the assigned technician can perform this action. Your unsaved text was kept.";
    }
    if (err.code === "requester_required") {
      return "Only the requester can close or reopen this support request.";
    }
    return "You do not have permission for this action. Your unsaved text was kept.";
  }
  if (err.status === 404) {
    return "This support request is no longer accessible or may have been reassigned. Refresh or return to the support request list.";
  }
  if (err.status === 412) {
    return "This support request was updated elsewhere. Your unsaved text was kept—refresh to see the latest version.";
  }
  if (err.status === 409) {
    if (err.code === "diagnosis_required") {
      return "Verified findings required: record verified findings in the technician desktop app before resolving this request.";
    }
    if (err.code === "already_assigned") {
      return "This support request has already been assigned to another technician. Refresh to view the latest details.";
    }
    if (err.code === "invalid_transition") {
      return "This action is no longer valid for the current status of the support request. Refresh to view the latest status.";
    }
    if (err.code === "idempotency_mismatch") {
      return "This action conflicted with a previous submission. Refresh and try again.";
    }
    return "This support request changed while your action was being processed. Refresh to view the latest details.";
  }
  if (err.status === 400) {
    if (err.code === "invalid_technician") {
      return "The selected technician account is unavailable or disabled. Choose an enabled technician and try again.";
    }
    if (err.code === "invalid_pending_reason") {
      return "The selected pending reason is not valid. Choose a supported pending reason and try again.";
    }
    if (err.code === "invalid_text") {
      return "The submitted note is invalid or exceeds the allowed length. Edit your text and try again.";
    }
    if (err.code === "verification_status_required") {
      return "Select a cause status and verification outcome, then submit again.";
    }
    return "The submitted details could not be accepted. Check your input and try again.";
  }
  if (err.status === 428) {
    return "The record version could not be verified. Refresh this support request and try again.";
  }
  if (err.status === 429) {
    return "Too many requests right now. Please wait a moment and try again. Your unsaved text was kept.";
  }
  return "Changes could not be saved right now. Your unsaved text was kept—please try again.";
}
