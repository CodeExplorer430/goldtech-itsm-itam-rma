import React, { useState } from "react";
import { Play } from "lucide-react";
import { Diagnosis, Ticket } from "../../lib/types";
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
  const hasVerifiedDiagnosis = Boolean(visibleDiagnosis);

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
            Requester Privacy Policy
          </h2>
          <p className="text-3xs leading-relaxed">
            Internal technical findings, verified diagnosis records, and unverified worklogs stay
            hidden from requesters. Intake details, status lifecycle updates, and final resolution
            summaries remain visible.
          </p>
        </div>
      ) : (
        <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
            Technical Findings &amp; Verified Diagnosis
          </h2>
          <div className="space-y-2 text-xs">
            <div>
              <span className="text-3xs uppercase font-semibold text-text-secondary block mb-1">
                Internal Findings
              </span>
              {findingsText ? (
                <p className="rounded-lg bg-canvas p-3 text-xs leading-relaxed text-text-primary whitespace-pre-wrap border border-border-default">
                  {findingsText}
                </p>
              ) : (
                <p className="text-3xs italic text-text-secondary">
                  No internal technical findings recorded yet.
                </p>
              )}
            </div>
            <div className="pt-2 border-t border-border-default">
              <span className="text-3xs uppercase font-semibold text-text-secondary block mb-1">
                Verified Diagnosis
              </span>
              {hasVerifiedDiagnosis && visibleDiagnosis ? (
                <div className="rounded-lg bg-canvas p-3 text-xs space-y-1.5 border border-border-default">
                  <p className="text-text-primary whitespace-pre-wrap">{visibleDiagnosis.text}</p>
                  <p className="text-3xs text-text-secondary font-mono">
                    Evidence: {visibleDiagnosis.evidence}
                  </p>
                  <p className="text-3xs text-text-secondary font-mono">
                    Work Cycle {visibleDiagnosis.workCycle} • Verified{" "}
                    {new Date(visibleDiagnosis.at).toLocaleString()}
                  </p>
                </div>
              ) : (
                <p className="text-3xs italic text-text-secondary">
                  No verified diagnosis recorded for the active work cycle.
                </p>
              )}
            </div>
          </div>
        </div>
      )}

      {canOperateTechnical && (
        <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
            Technician Service Actions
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
                <Play className="h-3.5 w-3.5" />
                <span>Start Technical Investigation</span>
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
                  Append Technical Worklog Note
                </label>
                <div className="flex gap-2">
                  <input
                    id="ticket-worklog-text"
                    type="text"
                    placeholder="Document test performed or component inspected..."
                    value={worklogText}
                    onChange={(e) => setWorklogText(e.target.value)}
                    className="flex-1 rounded-md border border-border-default px-2.5 py-1 text-xs focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                  <Button
                    variant="outline"
                    size="sm"
                    disabled={!worklogText.trim()}
                    onClick={handleAppendWorklog}
                    isLoading={isSubmittingAction}
                  >
                    Log Note
                  </Button>
                </div>
              </div>

              <div className="rounded-lg bg-surface-secondary border border-border-default p-3 text-3xs text-text-secondary">
                <span className="font-semibold text-text-primary block mb-0.5">
                  Workbench Policy Note (ADR-0007 / Platform Ownership):
                </span>
                Component fault diagnosis, continuity logs, and technical bench verification are
                performed in the WPF Technician Workbench. Ticket resolution requires a saved
                verified diagnosis.
              </div>

              <div className="pt-2 border-t border-border-default">
                <label
                  htmlFor="ticket-resolution-text"
                  className="block text-3xs font-semibold text-text-primary mb-1"
                >
                  Resolution Narrative (Required to complete ticket)
                </label>
                <div className="flex gap-2">
                  <input
                    id="ticket-resolution-text"
                    type="text"
                    placeholder="Document resolution details..."
                    value={resolutionText}
                    onChange={(e) => setResolutionText(e.target.value)}
                    className="flex-1 rounded-md border border-border-default px-2.5 py-1 text-xs focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                  <Button
                    variant="primary"
                    size="sm"
                    disabled={!resolutionText.trim()}
                    onClick={handleResolveTicket}
                    isLoading={isSubmittingAction}
                    className="bg-status-success hover:bg-emerald-700"
                  >
                    Resolve Ticket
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
