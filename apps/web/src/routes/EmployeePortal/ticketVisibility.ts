import { ApiError, formatApiError } from "../../lib/api-client";
import { Diagnosis, Ticket, TicketEvent, UserSession } from "../../lib/types";

export function formatTicketFindings(findings: Ticket["findings"]): string {
  if (Array.isArray(findings)) {
    return findings
      .map((entry) => entry.trim())
      .filter(Boolean)
      .join("\n");
  }
  return typeof findings === "string" ? findings.trim() : "";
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
    diagnosis: ticket.verifiedDiagnosisId ? diagnosis : null,
  };
}

export function formatTicketCommandError(err: unknown): string {
  if (!(err instanceof ApiError)) {
    return "Request failed. Please check your connection and try again.";
  }
  if (err.status === 412) {
    return "This support request was updated elsewhere. Your unsaved text was kept—refresh to see the latest version.";
  }
  if (err.status === 401) {
    return "Your session expired. Sign in again to continue. Your unsaved text was kept.";
  }
  if (err.status === 403) {
    return formatApiError(
      err,
      "You do not have permission for this action. Your unsaved text was kept."
    );
  }
  if (err.code === "diagnosis_required") {
    return "Verified findings required: record verified findings in the technician desktop app before marking this request as fixed.";
  }
  return formatApiError(err, "Changes could not be saved.");
}
