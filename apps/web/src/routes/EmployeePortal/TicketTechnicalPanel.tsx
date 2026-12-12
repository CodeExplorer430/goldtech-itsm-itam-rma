import React, { useState } from "react";
import { Play } from "lucide-react";
import {
  formatCauseStatusLabel,
  formatOutcomeStatusLabel,
  isExplicitDiagnosisVerification,
} from "../../lib/directory";
import { Diagnosis, Ticket } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { getVisibleTechnicalSummary } from "./ticketVisibility";

interface TicketTechnicalPanelProps {
  ticket: Ticket;
  diagnosis: Diagnosis | null;
  canReadTechnical: boolean;
  canOperateTechnical: boolean;
  isSubmittingAction: boolean;
  onCommand: (commandUrl: string, body?: unknown) => Promise<boolean>;
}

export const TicketTechnicalPanel: React.FC<TicketTechnicalPanelProps> = ({
  ticket,
  diagnosis,
  canReadTechnical,
  canOperateTechnical,
  isSubmittingAction,
  onCommand,
}) => {
  const [worklogText, setWorklogText] = useState("");
  const [resolutionText, setResolutionText] = useState("");

  const technicalSummary = getVisibleTechnicalSummary(
    ticket,
    diagnosis,
    canReadTechnical
  );
  const findingsText = technicalSummary.findingsText;
  const visibleDiagnosis = technicalSummary.diagnosis;
  const hasExplicitStatus = isExplicitDiagnosisVerification(visibleDiagnosis);
  const isLegacyUnverified = Boolean(visibleDiagnosis) && !hasExplicitStatus;

  const handleStartInvestigation = async () => {
    await onCommand(`/api/v1/tickets/${ticket.id}/start`);
  };

  const handleAppendWorklog = async () => {
    const trimmed = worklogText.trim();
    if (!trimmed) return;
    const ok = await onCommand(`/api/v1/tickets/${ticket.id}/worklogs`, {
      text: trimmed,
    });
    if (ok) {
      setWorklogText("");
    }
  };

  const handleResolveTicket = async () => {
    const trimmed = resolutionText.trim();
    if (!trimmed) return;
    const ok = await onCommand(`/api/v1/tickets/${ticket.id}/resolve`, {
      text: trimmed,
    });
    if (ok) {
      setResolutionText("");
    }
  };

  return (
    <>
      {!canReadTechnical ? (
        <div
          role="note"
          className="rounded-xl border border-border-default bg-surface-secondary p-4 text-xs text-text-secondary space-y-1"
        >
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-primary">
            Requester Privacy Notice
          </h2>
          <p className="text-3xs leading-relaxed">
            Internal technician notes, bench findings, and pending details stay private to the
            support team. Request details, status updates, and the final resolution remain visible.
          </p>
        </div>
      ) : (
        <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
            {isLegacyUnverified ? "Findings & Recorded Outcome" : "Findings & Verified Outcome"}
          </h2>
          <div className="space-y-2 text-xs">
            <div>
              <span className="text-3xs uppercase font-semibold text-text-secondary block mb-1">
                Findings
              </span>
              {findingsText ? (
                <p className="rounded-lg bg-canvas p-3 text-xs leading-relaxed text-text-primary whitespace-pre-wrap border border-border-default">
                  {findingsText}
                </p>
              ) : (
                <p className="text-3xs italic text-text-secondary">
                  No technician findings recorded yet.
                </p>
              )}
            </div>
            <div className="pt-2 border-t border-border-default">
              <span className="text-3xs uppercase font-semibold text-text-secondary block mb-1">
                {isLegacyUnverified ? "Recorded Outcome (Legacy)" : "Verified Outcome"}
              </span>
              {visibleDiagnosis ? (
                <div className="rounded-lg bg-canvas p-3 text-xs space-y-2 border border-border-default">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <Badge
                      variant={
                        hasExplicitStatus && visibleDiagnosis.causeStatus === "ConfirmedCause"
                          ? "info"
                          : "neutral"
                      }
                    >
                      Cause: {formatCauseStatusLabel(visibleDiagnosis.causeStatus)}
                    </Badge>
                    <Badge
                      variant={
                        !hasExplicitStatus
                          ? "warning"
                          : visibleDiagnosis.outcomeStatus === "VerifiedResolved"
                            ? "success"
                            : visibleDiagnosis.outcomeStatus === "Unresolved"
                              ? "warning"
                              : "neutral"
                      }
                    >
                      Outcome: {formatOutcomeStatusLabel(visibleDiagnosis.outcomeStatus)}
                    </Badge>
                  </div>
                  <p className="text-text-primary whitespace-pre-wrap">{visibleDiagnosis.text}</p>
                  <p className="text-3xs text-text-secondary font-mono">
                    Evidence: {visibleDiagnosis.evidence}
                  </p>
                  <p className="text-3xs text-text-secondary font-mono">
                    {hasExplicitStatus
                      ? `Attempt ${visibleDiagnosis.workCycle} • Verified ${new Date(visibleDiagnosis.at).toLocaleString()}`
                      : `Attempt ${visibleDiagnosis.workCycle} • Recorded ${new Date(visibleDiagnosis.at).toLocaleString()} — legacy status unverified; save fresh verification before resolving.`}
                  </p>
                </div>
              ) : (
                <p className="text-3xs italic text-text-secondary">
                  No verified findings recorded for this repair attempt yet.
                </p>
              )}
            </div>
          </div>
        </div>
      )}

      {canReadTechnical && canOperateTechnical && (
        <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
            Technician Actions
          </h2>

          {ticket.status === "Assigned" && (
            <div>
              <Button
                variant="primary"
                size="sm"
                onClick={handleStartInvestigation}
                isLoading={isSubmittingAction}
                className="gap-1.5 bg-brand-primary"
              >
                <Play className="h-3.5 w-3.5" aria-hidden="true" />
                <span>Start Work</span>
              </Button>
            </div>
          )}

          {ticket.status === "InProgress" && (
            <div className="space-y-3 pt-2">
              <div>
                <label
                  htmlFor="ticket-worklog-text"
                  className="block text-3xs font-semibold text-text-primary mb-1"
                >
                  Add Work Note
                </label>
                <div className="flex gap-2">
                  <input
                    id="ticket-worklog-text"
                    type="text"
                    placeholder="Record what was checked or tested..."
                    value={worklogText}
                    onChange={(e) => setWorklogText(e.target.value)}
                    className="flex-1 rounded-md border border-border-default bg-canvas px-2.5 py-1 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                  <Button
                    variant="outline"
                    size="sm"
                    disabled={!worklogText.trim()}
                    onClick={handleAppendWorklog}
                    isLoading={isSubmittingAction}
                  >
                    Save Note
                  </Button>
                </div>
              </div>

              <div className="rounded-lg bg-surface-secondary border border-border-default p-3 text-3xs text-text-secondary">
                <span className="font-semibold text-text-primary block mb-0.5">
                  Desktop Workbench Reminder:
                </span>
                Bench checks and verified findings are recorded in the technician desktop app before
                resolving a request.
              </div>

              <div className="pt-2 border-t border-border-default">
                <label
                  htmlFor="ticket-resolution-text"
                  className="block text-3xs font-semibold text-text-primary mb-1"
                >
                  Resolution Summary (required to resolve request)
                </label>
                <div className="flex gap-2">
                  <input
                    id="ticket-resolution-text"
                    type="text"
                    placeholder="Summarize the resolution or outcome..."
                    value={resolutionText}
                    onChange={(e) => setResolutionText(e.target.value)}
                    className="flex-1 rounded-md border border-border-default bg-canvas px-2.5 py-1 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                  <Button
                    variant="primary"
                    size="sm"
                    disabled={!resolutionText.trim()}
                    onClick={handleResolveTicket}
                    isLoading={isSubmittingAction}
                    className="bg-status-success-solid hover:bg-status-success-hover"
                  >
                    Resolve Request
                  </Button>
                </div>
              </div>
            </div>
          )}
        </div>
      )}
    </>
  );
};
