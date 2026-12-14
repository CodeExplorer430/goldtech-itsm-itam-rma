import React, { useState, useEffect, useCallback, useRef } from "react";
import { useParams, Link } from "react-router-dom";
import {
  ArrowLeft, Clock, User, CheckCircle2, AlertCircle, RefreshCw, RotateCcw,
  Check, FileText, Tag, MapPin, Building2, PauseCircle,
} from "lucide-react";
import { AcceptedDraftOrigin, Diagnosis, DraftOriginPage, HistoryPage, Ticket, TicketEvent } from "../../lib/types";
import {
  apiClient, ApiError, buildCommandFingerprint, formatApiError, isValidUuid,
  PendingCommandKeyState, resolvePendingCommandKey, shouldRotateCommandKey,
} from "../../lib/api-client";
import { CHANNEL_LABELS, formatPendingReasonLabel } from "../../lib/directory";
import { useAuth } from "../../lib/auth-context";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import { TicketAssignCard } from "./TicketAssignCard";
import { TicketTechnicalPanel } from "./TicketTechnicalPanel";
import {
  canPerformTechnicianActions,
  canReadTicketTechnical,
  formatTicketCommandError,
  formatTicketLoadError,
  getTicketEventDisplay,
  getTicketStatusBadgeMeta,
  isValidDiagnosisPayload,
} from "./ticketVisibility";

export {
  formatTicketFindings,
  canReadTicketTechnical,
  canPerformTechnicianActions,
  formatClaimCommandError,
  formatTicketCommandError,
  formatTicketLoadError,
  getTicketEventDisplay,
  getVisibleTechnicalSummary,
  isValidDiagnosisPayload,
} from "./ticketVisibility";

export interface TicketDetailProps {
  initialTicket?: Ticket | null;
  initialDiagnosis?: Diagnosis | null;
  initialHistory?: TicketEvent[];
  initialDraftOrigins?: AcceptedDraftOrigin[];
}

export const TicketDetail: React.FC<TicketDetailProps> = ({
  initialTicket = null,
  initialDiagnosis = null,
  initialHistory = [],
  initialDraftOrigins = [],
}) => {
  const { id } = useParams<{ id: string }>();
  const { session, isSupervisor } = useAuth();

  const hasInvalidRouteId = Boolean(id && !isValidUuid(id));
  const [ticket, setTicket] = useState<Ticket | null>(initialTicket);
  const [diagnosis, setDiagnosis] = useState<Diagnosis | null>(initialDiagnosis);
  const [draftOrigins, setDraftOrigins] = useState<AcceptedDraftOrigin[]>(initialDraftOrigins);
  const [history, setHistory] = useState<TicketEvent[]>(initialHistory);
  const [historyNextCursor, setHistoryNextCursor] = useState<number | null>(null);
  const [isLoading, setIsLoading] = useState(initialTicket === null && !hasInvalidRouteId);
  const [isLoadingMoreHistory, setIsLoadingMoreHistory] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(
    hasInvalidRouteId ? "Invalid support request identifier." : null
  );
  const [actionSuccessMsg, setActionSuccessMsg] = useState<string | null>(null);
  const [isSubmittingAction, setIsSubmittingAction] = useState(false);

  const pendingCommandRef = useRef<PendingCommandKeyState | null>(null);
  const isSubmittingRef = useRef(false);

  const fetchTicketData = useCallback(async () => {
    if (!id) return;
    if (!isValidUuid(id)) {
      setTicket(null);
      setDiagnosis(null);
      setDraftOrigins([]);
      setHistory([]);
      setHistoryNextCursor(null);
      setErrorMsg("Invalid support request identifier.");
      setIsLoading(false);
      return;
    }
    const encodedId = encodeURIComponent(id.trim());
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const ticketRes = await apiClient<Ticket>(`/api/v1/tickets/${encodedId}`);
      setTicket(ticketRes.data);
      const historyRes = await apiClient<HistoryPage>(`/api/v1/tickets/${encodedId}/history?limit=25`);
      setHistory(historyRes.data.items);
      setHistoryNextCursor(historyRes.data.nextCursor ?? null);

      const technicalAccess = canReadTicketTechnical(session, ticketRes.data);
      if (technicalAccess && ticketRes.data.verifiedDiagnosisId) {
        try {
          const diagRes = await apiClient<Diagnosis>(`/api/v1/tickets/${encodedId}/diagnosis`);
          setDiagnosis(isValidDiagnosisPayload(diagRes.data) ? diagRes.data : null);
        } catch (diagErr) {
          if (diagErr instanceof ApiError && (diagErr.status === 403 || diagErr.status === 404)) setDiagnosis(null);
          else throw diagErr;
        }
      } else {
        setDiagnosis(null);
      }

      if (technicalAccess) {
        try {
          const originsRes = await apiClient<DraftOriginPage>(`/api/v1/tickets/${encodedId}/draft-origins?limit=25`);
          setDraftOrigins(Array.isArray(originsRes.data.items) ? originsRes.data.items : []);
        } catch {
          setDraftOrigins([]);
        }
      } else {
        setDraftOrigins([]);
      }
    } catch (err) {
      setErrorMsg(formatTicketLoadError(err));
    } finally {
      setIsLoading(false);
    }
  }, [id, session]);

  const loadMoreHistory = async () => {
    if (!isValidUuid(id) || historyNextCursor === null || isLoadingMoreHistory) return;
    const encodedId = encodeURIComponent(id.trim());
    setIsLoadingMoreHistory(true);
    setErrorMsg(null);
    try {
      const params = new URLSearchParams({ limit: "25", after: String(historyNextCursor) });
      const historyRes = await apiClient<HistoryPage>(`/api/v1/tickets/${encodedId}/history?${params.toString()}`);
      setHistory((prev) => {
        const seen = new Set(prev.map((item) => item.id));
        const olderOrNewItems = historyRes.data.items.filter((item) => !seen.has(item.id));
        return [...prev, ...olderOrNewItems];
      });
      const returnedNextCursor = historyRes.data.nextCursor ?? null;
      const stuckOrEmpty =
        historyRes.data.items.length === 0 || returnedNextCursor === historyNextCursor;
      setHistoryNextCursor(stuckOrEmpty ? null : returnedNextCursor);
    } catch (err) {
      setErrorMsg(formatApiError(err, "Could not load more activity log entries."));
    } finally {
      setIsLoadingMoreHistory(false);
    }
  };

  useEffect(() => {
    fetchTicketData();
  }, [fetchTicketData]);

  const handleCommand = async (commandUrl: string, body: unknown = {}): Promise<boolean> => {
    if (!ticket || isSubmittingRef.current) return false;
    isSubmittingRef.current = true;
    setIsSubmittingAction(true);
    setErrorMsg(null);
    setActionSuccessMsg(null);

    const fingerprint = buildCommandFingerprint(commandUrl, ticket.version, body);
    const keyState = resolvePendingCommandKey(pendingCommandRef.current, fingerprint);
    pendingCommandRef.current = keyState;

    try {
      await apiClient<Ticket>(commandUrl, {
        method: "POST",
        version: ticket.version,
        body: JSON.stringify(body),
        idempotencyKey: keyState.key,
      });

      pendingCommandRef.current = null;
      setActionSuccessMsg("Changes saved.");
      await fetchTicketData();
      return true;
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingCommandRef.current = null;
      }
      setErrorMsg(formatTicketCommandError(err));
      return false;
    } finally {
      isSubmittingRef.current = false;
      setIsSubmittingAction(false);
    }
  };

  if (isLoading && !ticket) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading support request...</p>
      </div>
    );
  }

  if (!ticket) {
    return (
      <div className="max-w-2xl py-12 space-y-3">
        <AlertCircle className="h-8 w-8 text-status-danger" />
        <h2 className="text-base font-bold text-text-primary">Support Request Not Found</h2>
        <p className="text-xs text-text-secondary">
          {errorMsg || "This support request does not exist or is not accessible to your account."}
        </p>
        <Link to="/" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Back to Support Requests
        </Link>
      </div>
    );
  }

  const canReadTechnical = canReadTicketTechnical(session, ticket);
  const canOperateTechnical = canPerformTechnicianActions(session, ticket);
  const canSupervisorAssign =
    isSupervisor &&
    (ticket.status === "Open" || ticket.status === "Assigned" || ticket.status === "InProgress");
  const isRequesterOwner = Boolean(session?.id && ticket.requesterId === session.id);
  const statusBadge = getTicketStatusBadgeMeta(ticket.status);
  const hasOptionalContext = Boolean(
    ticket.equipmentReference || ticket.location || ticket.department
  );

  return (
    <div className="w-full space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Link
          to="/"
          className="inline-flex items-center gap-1.5 text-xs text-text-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
        >
          <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Back to Support Requests</span>
        </Link>
        <div className="flex items-center gap-2">
          <span className="font-mono text-3xs text-text-secondary tabular-nums">
            Record version v{ticket.version}
          </span>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => fetchTicketData()}
            title="Refresh latest details"
            aria-label="Refresh latest details"
          >
            <RefreshCw className="h-3 w-3" aria-hidden="true" />
          </Button>
        </div>
      </div>

      {errorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{errorMsg}</div>
        </div>
      )}

      {actionSuccessMsg && (
        <div className="flex items-start gap-2 rounded-md border border-status-success/30 bg-status-success/10 p-3 text-xs text-status-success">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{actionSuccessMsg}</div>
        </div>
      )}

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <div className="lg:col-span-8 space-y-5">
      {/* Support Request Details Card */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border-default pb-3">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-mono text-xs font-bold text-brand-primary">{ticket.id}</span>
            <Badge variant={statusBadge.variant}>{statusBadge.label}</Badge>
            <span className="text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
              Channel: {CHANNEL_LABELS[ticket.sourceChannel] ?? ticket.sourceChannel}
            </span>
          </div>
          <div className="flex items-center gap-1.5 text-3xs text-text-secondary">
            <Clock className="h-3 w-3" aria-hidden="true" />
            <span>Recorded {new Date(ticket.createdAt).toLocaleString()}</span>
          </div>
        </div>

        <h1 className="text-base font-bold text-text-primary">{ticket.title}</h1>

        {/* Pending Next Action Banner */}
        {ticket.pendingReason && (
          <div className="rounded-lg border border-status-warning/35 bg-status-warning/10 p-3 text-xs space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <PauseCircle className="h-4 w-4 text-status-warning shrink-0" aria-hidden="true" />
              <span className="font-semibold text-text-primary">Pending next action:</span>
              <Badge variant="warning">
                {formatPendingReasonLabel(ticket.pendingReason)}
              </Badge>
            </div>
            {canReadTechnical && ticket.pendingNote && (
              <p className="text-3xs text-text-primary pl-6 whitespace-pre-wrap">
                {ticket.pendingNote}
              </p>
            )}
          </div>
        )}

        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 pt-2 text-xs">
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">
              Reported By
            </span>
            <div className="flex items-center gap-1 text-text-primary mt-0.5">
              <User className="h-3.5 w-3.5 text-text-secondary" aria-hidden="true" />
              <span className="truncate">{ticket.reportedBy}</span>
            </div>
          </div>
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">
              Assigned Technician
            </span>
            <span className="font-mono text-xs text-text-primary mt-0.5 block truncate">
              {ticket.technicianId || "Unassigned"}
            </span>
          </div>
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">
              Requester Account
            </span>
            <span className="font-mono text-3xs text-text-secondary mt-0.5 block truncate">
              {ticket.requesterId}
            </span>
          </div>
        </div>

        {hasOptionalContext && (
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 pt-3 border-t border-border-default text-xs">
            {ticket.equipmentReference && (
              <div>
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Equipment / Service Tag
                </span>
                <div className="flex items-center gap-1 text-text-primary font-mono mt-0.5">
                  <Tag className="h-3 w-3 text-text-secondary shrink-0" aria-hidden="true" />
                  <span className="truncate">{ticket.equipmentReference}</span>
                </div>
              </div>
            )}
            {ticket.location && (
              <div>
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Location
                </span>
                <div className="flex items-center gap-1 text-text-primary mt-0.5">
                  <MapPin className="h-3 w-3 text-text-secondary shrink-0" aria-hidden="true" />
                  <span className="truncate">{ticket.location}</span>
                </div>
              </div>
            )}
            {ticket.department && (
              <div>
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Department
                </span>
                <div className="flex items-center gap-1 text-text-primary mt-0.5">
                  <Building2 className="h-3 w-3 text-text-secondary shrink-0" aria-hidden="true" />
                  <span className="truncate">{ticket.department}</span>
                </div>
              </div>
            )}
          </div>
        )}
      </div>

      {/* Reported Problem Section */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-2">
        <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
          Reported Problem
        </h2>
        <div className="rounded-lg bg-canvas p-3 text-xs leading-relaxed text-text-primary whitespace-pre-wrap font-sans border border-border-default">
          {ticket.description}
        </div>
      </div>

      {/* Supervisor Assignment / Handover Card */}
      {canSupervisorAssign && (
        <TicketAssignCard
          ticketId={ticket.id}
          currentTechnicianId={ticket.technicianId}
          isSubmitting={isSubmittingAction}
          onAssign={(url, body) => handleCommand(url, body)}
        />
      )}

      <TicketTechnicalPanel
        ticket={ticket}
        diagnosis={canReadTechnical ? diagnosis : null}
        draftOrigins={canReadTechnical ? draftOrigins : []}
        canReadTechnical={canReadTechnical}
        canOperateTechnical={canOperateTechnical}
      />

      {/* Requester Lifecycle Actions (Close / Reopen) */}
      {ticket.status === "Resolved" && (
        <div className="rounded-xl border border-status-success/30 bg-status-success/5 p-4 flex flex-wrap items-center justify-between gap-3">
          <div>
            <h3 className="text-xs font-bold text-status-success">Support Request Resolved</h3>
            <p className="text-3xs text-text-secondary mt-0.5">
              {isRequesterOwner
                ? "Please check your equipment and either close this request or reopen it if the issue continues."
                : "Waiting for the requester to confirm and close or reopen this request."}
            </p>
          </div>
          {isRequesterOwner && (
            <div className="flex items-center gap-2">
              <Button
                variant="outline"
                size="sm"
                onClick={() => handleCommand(`/api/v1/tickets/${encodeURIComponent(ticket.id)}/reopen`)}
                isLoading={isSubmittingAction}
                className="gap-1 border-status-warning text-status-warning hover:bg-status-warning/10"
              >
                <RotateCcw className="h-3 w-3" aria-hidden="true" />
                <span>Reopen Request</span>
              </Button>
              <Button
                variant="primary"
                size="sm"
                onClick={() => handleCommand(`/api/v1/tickets/${encodeURIComponent(ticket.id)}/close`)}
                isLoading={isSubmittingAction}
                className="gap-1 bg-status-success-solid hover:bg-status-success-hover"
              >
                <Check className="h-3 w-3" aria-hidden="true" />
                <span>Confirm &amp; Close</span>
              </Button>
            </div>
          )}
        </div>
      )}
        </div>

        {/* Activity Log */}
        <div className="lg:col-span-4 rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
        <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5">
          <FileText className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Activity Log</span>
        </h2>

        {history.length === 0 ? (
          <p className="text-3xs text-text-secondary py-2">No activity recorded yet.</p>
        ) : (
          <div className="space-y-2 border-l-2 border-border-default pl-3 ml-2">
            {history.map((event) => {
              const eventDisplay = getTicketEventDisplay(event, canReadTechnical);
              return (
                <div key={event.id} className="relative text-xs space-y-0.5">
                  <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                    <span className="font-semibold text-brand-primary">{event.action}</span>
                    <span className="font-mono text-3xs text-text-secondary">
                      by {event.actorId.slice(0, 8)}... at {new Date(event.at).toLocaleString()}
                    </span>
                  </div>
                  {eventDisplay.isPlaceholder ? (
                    <p className="text-3xs italic text-text-secondary bg-canvas p-1.5 rounded border border-border-default">
                      {eventDisplay.displayText}
                    </p>
                  ) : (
                    <p className="text-3xs text-text-primary bg-canvas p-1.5 rounded border border-border-default font-mono whitespace-pre-wrap">
                      {eventDisplay.displayText}
                    </p>
                  )}
                </div>
              );
            })}
          </div>
        )}

        {historyNextCursor !== null && (
          <div className="pt-2 text-center">
            <Button
              variant="outline"
              size="sm"
              onClick={loadMoreHistory}
              isLoading={isLoadingMoreHistory}
              className="text-xs"
            >
              Load More Activity
            </Button>
          </div>
        )}
        </div>
      </div>
    </div>
  );
};
