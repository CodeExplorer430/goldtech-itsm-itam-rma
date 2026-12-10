import React, { useState, useEffect, useCallback, useRef } from "react";
import { useParams, Link } from "react-router-dom";
import {
  ArrowLeft,
  Clock,
  User,
  CheckCircle2,
  AlertCircle,
  RefreshCw,
  RotateCcw,
  Check,
  FileText,
} from "lucide-react";
import {
  Diagnosis,
  HistoryPage,
  Ticket,
  TicketEvent,
  TicketStatus,
} from "../../lib/types";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import { TicketTechnicalPanel } from "./TicketTechnicalPanel";
import {
  canPerformTechnicianActions,
  canReadTicketTechnical,
  formatTicketCommandError,
  getTicketEventDisplay,
} from "./ticketVisibility";

export {
  formatTicketFindings,
  canReadTicketTechnical,
  canPerformTechnicianActions,
  getTicketEventDisplay,
  getVisibleTechnicalSummary,
} from "./ticketVisibility";

type TicketBadgeVariant = NonNullable<React.ComponentProps<typeof Badge>["variant"]>;

const STATUS_BADGE_MAP: Record<TicketStatus, { variant: TicketBadgeVariant; label: string }> = {
  Open: { variant: "info", label: "Open" },
  Assigned: { variant: "warning", label: "Assigned" },
  InProgress: { variant: "warning", label: "In Progress" },
  Resolved: { variant: "success", label: "Resolved" },
  Closed: { variant: "neutral", label: "Closed" },
};

export const TicketDetail: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { session } = useAuth();

  const [ticket, setTicket] = useState<Ticket | null>(null);
  const [diagnosis, setDiagnosis] = useState<Diagnosis | null>(null);
  const [history, setHistory] = useState<TicketEvent[]>([]);
  const [historyNextCursor, setHistoryNextCursor] = useState<number | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isLoadingMoreHistory, setIsLoadingMoreHistory] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [actionSuccessMsg, setActionSuccessMsg] = useState<string | null>(null);
  const [isSubmittingAction, setIsSubmittingAction] = useState(false);

  // Stable pending command idempotency key across retries of the exact same command/version/payload
  const pendingCommandRef = useRef<PendingCommandKeyState | null>(null);

  const fetchTicketData = useCallback(async () => {
    if (!id) return;
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const ticketRes = await apiClient<Ticket>(`/api/v1/tickets/${id}`);
      setTicket(ticketRes.data);

      const historyRes = await apiClient<HistoryPage>(
        `/api/v1/tickets/${id}/history?limit=25`
      );
      setHistory(historyRes.data.items);
      setHistoryNextCursor(historyRes.data.nextCursor ?? null);

      // Never call /diagnosis for requesters or unassigned technicians; backend enforces 403.
      const technicalAccess = canReadTicketTechnical(session, ticketRes.data);
      if (technicalAccess && ticketRes.data.verifiedDiagnosisId) {
        try {
          const diagRes = await apiClient<Diagnosis>(`/api/v1/tickets/${id}/diagnosis`);
          setDiagnosis(diagRes.data && typeof diagRes.data.id === "string" ? diagRes.data : null);
        } catch (diagErr) {
          if (diagErr instanceof ApiError && (diagErr.status === 403 || diagErr.status === 404)) {
            setDiagnosis(null);
          } else {
            throw diagErr;
          }
        }
      } else {
        setDiagnosis(null);
      }
    } catch (err) {
      setErrorMsg(formatApiError(err, "Failed to retrieve ticket record from server."));
    } finally {
      setIsLoading(false);
    }
  }, [id, session]);

  const loadMoreHistory = async () => {
    if (!id || historyNextCursor === null || isLoadingMoreHistory) return;
    setIsLoadingMoreHistory(true);
    setErrorMsg(null);
    try {
      const params = new URLSearchParams({
        limit: "25",
        after: String(historyNextCursor),
      });
      const historyRes = await apiClient<HistoryPage>(
        `/api/v1/tickets/${id}/history?${params.toString()}`
      );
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
      setErrorMsg(formatApiError(err, "Failed to retrieve additional audit history."));
    } finally {
      setIsLoadingMoreHistory(false);
    }
  };

  useEffect(() => {
    fetchTicketData();
  }, [fetchTicketData]);

  const handleCommand = async (commandUrl: string, body: unknown = {}): Promise<boolean> => {
    if (!ticket) return false;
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
      setActionSuccessMsg("Operation committed successfully.");
      await fetchTicketData();
      return true;
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingCommandRef.current = null;
      }
      setErrorMsg(formatTicketCommandError(err));
      return false;
    } finally {
      setIsSubmittingAction(false);
    }
  };

  if (isLoading && !ticket) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading ticket #{id}...</p>
      </div>
    );
  }

  if (!ticket) {
    return (
      <div className="max-w-2xl mx-auto py-12 text-center space-y-3">
        <AlertCircle className="mx-auto h-8 w-8 text-status-danger" />
        <h2 className="text-base font-bold text-text-primary">Ticket Not Found or Inaccessible</h2>
        <p className="text-xs text-text-secondary">
          {errorMsg || "The requested ticket ID does not exist or you lack visibility."}
        </p>
        <Link to="/" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Back to Queue
        </Link>
      </div>
    );
  }

  const canReadTechnical = canReadTicketTechnical(session, ticket);
  const canOperateTechnical = canPerformTechnicianActions(session, ticket);
  const isRequesterOwner = Boolean(session?.id && ticket.requesterId === session.id);
  const statusBadge = STATUS_BADGE_MAP[ticket.status];

  return (
    <div className="max-w-3xl mx-auto space-y-4">
      <div className="flex items-center justify-between">
        <Link to="/" className="inline-flex items-center gap-1.5 text-xs text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-3.5 w-3.5" />
          <span>Back to Ticket Queue</span>
        </Link>
        <div className="flex items-center gap-2">
          <span className="font-mono text-3xs text-text-secondary tabular-nums">ETag: &quot;{ticket.version}&quot;</span>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => fetchTicketData()}
            title="Sync latest state"
            aria-label="Sync latest state"
          >
            <RefreshCw className="h-3 w-3" aria-hidden="true" />
          </Button>
        </div>
      </div>

      {errorMsg && (
        <div role="alert" className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger">
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{errorMsg}</div>
        </div>
      )}

      {actionSuccessMsg && (
        <div className="flex items-start gap-2 rounded-md border border-status-success/30 bg-status-success/10 p-3 text-xs text-status-success">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{actionSuccessMsg}</div>
        </div>
      )}

      {/* Ticket Details Card */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border-default pb-3">
          <div className="flex items-center gap-2">
            <span className="font-mono text-xs font-bold text-brand-primary">{ticket.id}</span>
            {statusBadge ? <Badge variant={statusBadge.variant}>{statusBadge.label}</Badge> : <Badge variant="default">{ticket.status}</Badge>}
            <span className="font-mono text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
              Channel: {ticket.sourceChannel}
            </span>
          </div>
          <div className="flex items-center gap-1.5 text-3xs text-text-secondary">
            <Clock className="h-3 w-3" />
            <span>Created {new Date(ticket.createdAt).toLocaleString()}</span>
          </div>
        </div>

        <h1 className="text-base font-bold text-text-primary">{ticket.title}</h1>

        <div className="grid grid-cols-2 sm:grid-cols-3 gap-3 pt-2 text-xs">
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Reported By</span>
            <div className="flex items-center gap-1 text-text-primary mt-0.5">
              <User className="h-3.5 w-3.5 text-text-secondary" />
              <span className="truncate">{ticket.reportedBy}</span>
            </div>
          </div>
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Assigned Technician</span>
            <span className="font-mono text-xs text-text-primary mt-0.5 block truncate">{ticket.technicianId || "Unassigned"}</span>
          </div>
          <div>
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Requester UUID</span>
            <span className="font-mono text-3xs text-text-secondary mt-0.5 block truncate">{ticket.requesterId}</span>
          </div>
        </div>
      </div>

      {/* Description Section */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-2">
        <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
          Reported Problem Narrative
        </h2>
        <div className="rounded-lg bg-canvas p-3 text-xs leading-relaxed text-text-primary whitespace-pre-wrap font-sans border border-border-default">
          {ticket.description}
        </div>
      </div>

      <TicketTechnicalPanel
        ticket={ticket}
        diagnosis={diagnosis}
        canReadTechnical={canReadTechnical}
        canOperateTechnical={canOperateTechnical}
        isSubmittingAction={isSubmittingAction}
        onCommand={handleCommand}
      />

      {/* Requester Lifecycle Actions (Close / Reopen) */}
      {ticket.status === "Resolved" && (
        <div className="rounded-xl border border-status-success/30 bg-status-success/5 p-4 flex flex-wrap items-center justify-between gap-3">
          <div>
            <h3 className="text-xs font-bold text-status-success">Technician Resolved Issue</h3>
            <p className="text-3xs text-text-secondary mt-0.5">
              {isRequesterOwner
                ? "Please verify workstation operations and either close or reopen this ticket."
                : "Awaiting requester confirmation to close or reopen this ticket."}
            </p>
          </div>
          {isRequesterOwner && (
            <div className="flex items-center gap-2">
              <Button
                variant="outline"
                size="sm"
                onClick={() => handleCommand(`/api/v1/tickets/${ticket.id}/reopen`)}
                isLoading={isSubmittingAction}
                className="gap-1 border-status-warning text-status-warning hover:bg-status-warning/10"
              >
                <RotateCcw className="h-3 w-3" />
                <span>Reopen Ticket</span>
              </Button>
              <Button
                variant="primary"
                size="sm"
                onClick={() => handleCommand(`/api/v1/tickets/${ticket.id}/close`)}
                isLoading={isSubmittingAction}
                className="gap-1 bg-status-success hover:bg-emerald-700"
              >
                <Check className="h-3 w-3" />
                <span>Confirm &amp; Close</span>
              </Button>
            </div>
          )}
        </div>
      )}

      {/* Retained Chronological Audit History */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
        <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5">
          <FileText className="h-3.5 w-3.5" />
          <span>Retained Audit History (Immutable Log)</span>
        </h2>

        {history.length === 0 ? (
          <p className="text-3xs text-text-secondary py-2">No history recorded yet.</p>
        ) : (
          <div className="space-y-2 border-l-2 border-border-default pl-3 ml-2">
            {history.map((event) => {
              const eventDisplay = getTicketEventDisplay(event, canReadTechnical);
              return (
                <div key={event.id} className="relative text-xs space-y-0.5">
                  <div className="flex items-center gap-2">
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
              Load More History
            </Button>
          </div>
        )}
      </div>
    </div>
  );
};
