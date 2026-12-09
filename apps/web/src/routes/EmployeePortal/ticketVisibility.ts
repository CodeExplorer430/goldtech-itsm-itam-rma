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
    return "Request failed. Please verify connection and retry.";
  }
  if (err.status === 412) {
    return "Record concurrency conflict (HTTP 412): The ticket was modified elsewhere. Your unsaved text was preserved—refresh to review the latest version.";
  }
  if (err.status === 401) {
    return "Session expired or unauthorized (HTTP 401). Your unsaved text was preserved.";
  }
  if (err.status === 403) {
    return formatApiError(
      err,
      "Permission denied (HTTP 403). Your unsaved text was preserved."
    );
  }
  if (err.code === "diagnosis_required") {
    return "Verified diagnosis required: Technical fault assessment and diagnosis verification must be recorded via the WPF Service Workbench before completing resolution (ADR-0007).";
  }
  return formatApiError(err, "Command rejected by server.");
}
