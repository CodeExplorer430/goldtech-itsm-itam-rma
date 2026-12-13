import React from "react";
import { Monitor, Sparkles } from "lucide-react";
import {
  formatCauseStatusLabel,
  formatOutcomeStatusLabel,
  isExplicitDiagnosisVerification,
} from "../../lib/directory";
import { AcceptedDraftOrigin, Diagnosis, Ticket } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { getVisibleTechnicalSummary } from "./ticketVisibility";

interface TicketTechnicalPanelProps {
  ticket: Ticket;
  diagnosis: Diagnosis | null;
  draftOrigins?: AcceptedDraftOrigin[];
  canReadTechnical: boolean;
  canOperateTechnical: boolean;
}

export const TicketTechnicalPanel: React.FC<TicketTechnicalPanelProps> = ({
  ticket,
  diagnosis,
  draftOrigins = [],
  canReadTechnical,
  canOperateTechnical,
}) => {
  const technicalSummary = getVisibleTechnicalSummary(
    ticket,
    diagnosis,
    canReadTechnical
  );
  const findingsText = technicalSummary.findingsText;
  const visibleDiagnosis = technicalSummary.diagnosis;
  const hasExplicitStatus = isExplicitDiagnosisVerification(visibleDiagnosis);
  const isLegacyUnverified = Boolean(visibleDiagnosis) && !hasExplicitStatus;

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
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
              {isLegacyUnverified ? "Findings & Recorded Outcome" : "Findings & Verified Outcome"}
            </h2>
            <Badge variant="neutral">Read-only on Web</Badge>
          </div>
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

            {draftOrigins.length > 0 && (
              <div className="pt-2 border-t border-border-default space-y-2">
                <div className="flex items-center gap-1.5">
                  <Sparkles className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />
                  <span className="text-3xs uppercase font-semibold text-text-secondary">
                    Accepted AI Draft Provenance ({draftOrigins.length})
                  </span>
                </div>
                <div className="space-y-2">
                  {draftOrigins.map((origin) => (
                    <div
                      key={origin.id}
                      className="rounded-lg bg-canvas p-2.5 text-3xs border border-border-default space-y-1"
                    >
                      <div className="flex items-center justify-between gap-2 text-text-secondary font-mono">
                        <span>{origin.operation} (v{origin.acceptedTicketVersion})</span>
                        <span>{new Date(origin.at).toLocaleString()}</span>
                      </div>
                      <p className="text-text-secondary">
                        <span className="font-semibold text-text-primary">Original: </span>
                        {origin.sourceText}
                      </p>
                      <p className="text-text-primary">
                        <span className="font-semibold">Accepted: </span>
                        {origin.acceptedText}
                      </p>
                    </div>
                  ))}
                </div>
              </div>
            )}
          </div>
        </div>
      )}

      {canReadTechnical && canOperateTechnical && (
        <div
          role="note"
          className="rounded-xl border border-brand-primary/25 bg-surface-secondary p-4 text-xs text-text-secondary flex items-start gap-2.5"
        >
          <Monitor className="h-4 w-4 shrink-0 text-brand-primary mt-0.5" aria-hidden="true" />
          <div className="space-y-1">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-primary">
              Use Desktop Workbench for Technical Actions
            </h2>
            <p className="text-3xs leading-relaxed">
              Per Goldtech platform ownership (ADR-0002), starting work, recording findings, saving
              work notes, setting pending status, verifying diagnosis, and resolving requests are
              performed exclusively in the Goldtech Technician Desktop (WPF) application. The Web
              portal displays technical history and outcomes read-only.
            </p>
          </div>
        </div>
      )}
    </>
  );
};
