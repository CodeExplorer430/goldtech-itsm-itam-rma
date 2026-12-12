import React, { useState, useEffect, useCallback, useRef } from "react";
import { Link, useNavigate } from "react-router-dom";
import { PlusCircle, PhoneCall, Search, Filter, RefreshCw, AlertCircle, CheckCircle2, Inbox, ChevronRight } from "lucide-react";
import { Ticket, TicketStatus, TicketListResponse, UnassignedTicketPage, UnassignedTicketSummary } from "../../lib/types";
import { apiClient, buildCommandFingerprint, formatApiError, PendingCommandKeyState, resolvePendingCommandKey, shouldRotateCommandKey } from "../../lib/api-client";
import { CHANNEL_LABELS, formatPendingReasonLabel } from "../../lib/directory";
import { useAuth } from "../../lib/auth-context";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import { UnassignedQueueView } from "./UnassignedQueueView";
import { formatClaimCommandError, formatUnassignedQueueError, getTicketStatusBadgeMeta, isClaimStaleItemError } from "./ticketVisibility";

type QueueTab = "assigned" | "unassigned";

export interface TicketListProps {
  initialTickets?: Ticket[];
  initialNextCursor?: string | null;
}

export const TicketList: React.FC<TicketListProps> = ({
  initialTickets = [],
  initialNextCursor = null,
}) => {
  const navigate = useNavigate();
  const { isTechnician, isSupervisor } = useAuth();
  const canUseStaffQueue = isTechnician || isSupervisor;

  const [activeTab, setActiveTab] = useState<QueueTab>("assigned");

  const [tickets, setTickets] = useState<Ticket[]>(initialTickets);
  const [nextCursor, setNextCursor] = useState<string | null>(initialNextCursor);
  const [isLoading, setIsLoading] = useState<boolean>(initialTickets.length === 0);
  const [hasLoadedMore, setHasLoadedMore] = useState<boolean>(false);

  const [unassignedTickets, setUnassignedTickets] = useState<UnassignedTicketSummary[]>([]);
  const [unassignedNextCursor, setUnassignedNextCursor] = useState<string | null>(null);
  const [isLoadingUnassigned, setIsLoadingUnassigned] = useState<boolean>(false);
  const [hasLoadedMoreUnassigned, setHasLoadedMoreUnassigned] = useState<boolean>(false);
  const [claimingId, setClaimingId] = useState<string | null>(null);
  const claimingRef = useRef<string | null>(null);
  const pendingClaimKeyRef = useRef<PendingCommandKeyState | null>(null);

  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [successMsg, setSuccessMsg] = useState<string | null>(null);
  const [statusFilter, setStatusFilter] = useState<string>("all");
  const [searchTerm, setSearchTerm] = useState("");

  const loadTickets = useCallback(async (cursor?: string, silent = false) => {
    if (!silent) {
      setIsLoading(true);
      setErrorMsg(null);
    }
    try {
      const queryParams = new URLSearchParams({ limit: "25" });
      if (cursor) queryParams.set("cursor", cursor);

      const res = await apiClient<TicketListResponse>(`/api/v1/tickets?${queryParams.toString()}`);
      if (cursor) {
        setTickets((prev) => [...prev, ...res.data.items]);
        setHasLoadedMore(true);
      } else {
        setTickets(res.data.items);
        setHasLoadedMore(false);
      }
      setNextCursor(res.data.nextCursor);
      setErrorMsg(null);
    } catch (err) {
      if (!silent) setErrorMsg(formatApiError(err, "Could not load support requests. Please try again."));
    } finally {
      if (!silent) setIsLoading(false);
    }
  }, []);

  const loadUnassigned = useCallback(async (cursor?: string, silent = false) => {
    if (!silent) {
      setIsLoadingUnassigned(true);
      setErrorMsg(null);
    }
    try {
      const queryParams = new URLSearchParams({ limit: "25" });
      if (cursor) queryParams.set("cursor", cursor);

      const res = await apiClient<UnassignedTicketPage>(
        `/api/v1/tickets/unassigned?${queryParams.toString()}`
      );
      if (cursor) {
        setUnassignedTickets((prev) => [...prev, ...res.data.items]);
        setHasLoadedMoreUnassigned(true);
      } else {
        setUnassignedTickets(res.data.items);
        setHasLoadedMoreUnassigned(false);
      }
      setUnassignedNextCursor(res.data.nextCursor);
      setErrorMsg(null);
    } catch (err) {
      if (!silent) setErrorMsg(formatUnassignedQueueError(err));
    } finally {
      if (!silent) setIsLoadingUnassigned(false);
    }
  }, []);

  useEffect(() => {
    loadTickets();
  }, [loadTickets]);

  useEffect(() => {
    if (activeTab === "unassigned" && canUseStaffQueue) {
      loadUnassigned();
    }
  }, [activeTab, canUseStaffQueue, loadUnassigned]);

  useAutoRefresh(
    () => (activeTab === "unassigned" && canUseStaffQueue ? loadUnassigned(undefined, true) : loadTickets(undefined, true)),
    {
      intervalMs: 30000,
      enabled:
        claimingId === null &&
        (activeTab === "unassigned" && canUseStaffQueue
          ? !isLoadingUnassigned && !hasLoadedMoreUnassigned
          : !isLoading && !hasLoadedMore),
    }
  );

  const handleClaimJob = async (item: UnassignedTicketSummary) => {
    if (claimingRef.current !== null) return;
    claimingRef.current = item.id;
    setErrorMsg(null);
    setSuccessMsg(null);
    const url = `/api/v1/tickets/${item.id}/claim`;
    const body = { note: null };
    const keyState = resolvePendingCommandKey(
      pendingClaimKeyRef.current,
      buildCommandFingerprint(url, item.version, body)
    );
    pendingClaimKeyRef.current = keyState;
    setClaimingId(item.id);
    try {
      const res = await apiClient<Ticket>(url, {
        method: "POST",
        version: item.version,
        body: JSON.stringify(body),
        idempotencyKey: keyState.key,
      });
      pendingClaimKeyRef.current = null;
      setSuccessMsg(`Claimed "${res.data.title}". Opening support request...`);
      navigate(`/tickets/${res.data.id}`);
    } catch (err) {
      if (shouldRotateCommandKey(err)) pendingClaimKeyRef.current = null;
      if (isClaimStaleItemError(err)) {
        setUnassignedTickets((prev) => prev.filter((row) => row.id !== item.id));
      }
      setErrorMsg(formatClaimCommandError(err));
    } finally {
      claimingRef.current = null;
      setClaimingId(null);
    }
  };

  const filtered = tickets.filter((t) => {
    const q = searchTerm.toLowerCase();
    const matchesStatus = statusFilter === "all" || t.status === statusFilter;
    const matchesSearch =
      t.title.toLowerCase().includes(q) ||
      t.id.toLowerCase().includes(q) ||
      t.reportedBy.toLowerCase().includes(q) ||
      (t.equipmentReference?.toLowerCase().includes(q) ?? false);
    return matchesStatus && matchesSearch;
  });

  const getStatusBadge = (status: TicketStatus) => {
    const badge = getTicketStatusBadgeMeta(status);
    return <Badge variant={badge.variant}>{badge.label}</Badge>;
  };

  const activeLoading = activeTab === "unassigned" ? isLoadingUnassigned : isLoading;
  const activeNextCursor = activeTab === "unassigned" ? unassignedNextCursor : nextCursor;

  return (
    <div className="w-full space-y-4">
      {/* Page Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <h1 className="text-lg sm:text-xl font-bold text-text-primary">Support Requests</h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Track support requests assigned to you or submitted by your team.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => (activeTab === "unassigned" ? loadUnassigned() : loadTickets())}
            disabled={activeLoading}
            className="gap-1.5"
            title="Refresh list"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${activeLoading ? "animate-spin" : ""}`} aria-hidden="true" />
            <span>Refresh</span>
          </Button>
          {canUseStaffQueue && (
            <Link
              to="/manual-intake"
              className={buttonVariants({
                variant: "secondary",
                size: "sm",
                className: "gap-1.5",
              })}
            >
              <PhoneCall className="h-3.5 w-3.5" aria-hidden="true" />
              <span>Record phone / walk-in request</span>
            </Link>
          )}
          <Link
            to="/tickets/new"
            className={buttonVariants({
              variant: "primary",
              size: "sm",
              className: "gap-1.5 bg-brand-primary",
            })}
          >
            <PlusCircle className="h-3.5 w-3.5" aria-hidden="true" />
            <span>New Request</span>
          </Link>
        </div>
      </div>

      {/* Staff Queue Tabs */}
      {canUseStaffQueue && (
        <div
          role="tablist"
          aria-label="Support request views"
          className="inline-flex flex-wrap rounded-lg border border-border-default bg-surface-secondary p-1 gap-1"
        >
          <button
            type="button"
            role="tab"
            aria-selected={activeTab === "assigned"}
            onClick={() => setActiveTab("assigned")}
            className={`rounded-md px-3 py-1.5 text-xs font-semibold transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring ${
              activeTab === "assigned"
                ? "bg-surface-pure text-brand-primary border border-border-default"
                : "text-text-secondary hover:text-text-primary"
            }`}
          >
            {isSupervisor ? "All requests" : "My requests"}
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={activeTab === "unassigned"}
            onClick={() => setActiveTab("unassigned")}
            className={`rounded-md px-3 py-1.5 text-xs font-semibold transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring ${
              activeTab === "unassigned"
                ? "bg-surface-pure text-brand-primary border border-border-default"
                : "text-text-secondary hover:text-text-primary"
            }`}
          >
            Unassigned queue
          </button>
        </div>
      )}

      {errorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{errorMsg}</div>
        </div>
      )}

      {successMsg && (
        <div className="flex items-start gap-2 rounded-md border border-status-success/30 bg-status-success/10 p-3 text-xs text-status-success">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{successMsg}</div>
        </div>
      )}

      {/* Filter & Search Bar */}
      <div className="flex flex-wrap flex-col sm:flex-row items-stretch sm:items-center gap-2 bg-surface-pure p-2 rounded-lg border border-border-default">
        <div className="relative flex-1 min-w-0 w-full">
          <Search className="absolute left-2.5 top-2 h-3.5 w-3.5 text-text-secondary" aria-hidden="true" />
          <input
            type="text"
            aria-label="Search support requests"
            placeholder="Search by reference, problem, reporter, or equipment..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full pl-8 pr-3 py-1 text-xs rounded-md border border-border-default bg-canvas focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
        </div>
        {activeTab === "assigned" && (
          <div className="flex items-center gap-1.5 w-full sm:w-auto">
            <Filter className="h-3.5 w-3.5 text-text-secondary shrink-0" aria-hidden="true" />
            <select
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              aria-label="Filter support requests by status"
              className="w-full sm:w-auto rounded-md border border-border-default bg-surface-pure px-2 py-1 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring cursor-pointer"
            >
              <option value="all">All Statuses</option>
              <option value="Open">Open</option>
              <option value="Assigned">Assigned</option>
              <option value="InProgress">In Progress</option>
              <option value="Resolved">Resolved</option>
              <option value="Closed">Closed</option>
            </select>
          </div>
        )}
      </div>

      {activeTab === "unassigned" && canUseStaffQueue ? (
        <UnassignedQueueView
          items={unassignedTickets}
          isLoading={isLoadingUnassigned}
          isTechnician={isTechnician}
          isSupervisor={isSupervisor}
          claimingId={claimingId}
          searchTerm={searchTerm}
          onClaim={handleClaimJob}
        />
      ) : (
        <>
          {/* Mobile Card List (< sm screens) */}
          <div className="block sm:hidden space-y-2.5">
            {isLoading && tickets.length === 0 ? (
              <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
                <div className="flex flex-col items-center gap-2">
                  <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
                  <span className="text-xs">Loading support requests...</span>
                </div>
              </div>
            ) : filtered.length === 0 ? (
              <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
                <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" aria-hidden="true" />
                <p className="font-semibold text-text-primary text-xs">No Support Requests</p>
                <p className="mt-0.5 text-3xs">
                  {searchTerm || statusFilter !== "all"
                    ? "Adjust active search or status filters."
                    : "Submit a new support request using the button above."}
                </p>
              </div>
            ) : (
              filtered.map((ticket) => (
                <Link
                  key={ticket.id}
                  to={`/tickets/${ticket.id}`}
                  className="block rounded-lg border border-border-default bg-surface-pure p-3 hover:border-brand-primary transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
                >
                  <div className="flex items-center justify-between gap-2 mb-1.5">
                    <span className="font-mono text-xs font-semibold text-brand-primary">
                      {ticket.id.slice(0, 8)}...
                    </span>
                    <div className="flex items-center gap-1">
                      {ticket.pendingReason && (
                        <Badge variant="warning">
                          {formatPendingReasonLabel(ticket.pendingReason)}
                        </Badge>
                      )}
                      {getStatusBadge(ticket.status)}
                    </div>
                  </div>
                  <h2 className="text-xs font-semibold text-text-primary line-clamp-2 mb-2">
                    {ticket.title}
                  </h2>
                  <div className="flex flex-wrap items-center justify-between gap-2 text-3xs text-text-secondary border-t border-border-default/60 pt-2">
                    <div className="flex items-center gap-2">
                      <span className="px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                        {CHANNEL_LABELS[ticket.sourceChannel] ?? ticket.sourceChannel}
                      </span>
                      <span>{ticket.reportedBy}</span>
                    </div>
                    <div className="flex items-center gap-1 text-brand-primary font-medium">
                      <span>Open</span>
                      <ChevronRight className="h-3 w-3" aria-hidden="true" />
                    </div>
                  </div>
                </Link>
              ))
            )}
          </div>

          {/* High-Density Data Table (>= sm screens) */}
          <div className="hidden sm:block rounded-lg border border-border-default bg-surface-pure overflow-hidden">
            <div className="overflow-x-auto">
              <table className="w-full text-left text-xs text-text-primary">
                <thead className="bg-surface-secondary border-b border-border-default text-3xs uppercase font-bold text-text-secondary h-8">
                  <tr>
                    <th scope="col" className="px-4 py-2 font-semibold">Reference</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Problem</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Channel</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Status</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Reported By</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Version</th>
                    <th scope="col" className="px-4 py-2 font-semibold">Created</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border-default">
                  {isLoading && tickets.length === 0 ? (
                    <tr>
                      <td colSpan={7} className="px-4 py-12 text-center text-text-secondary">
                        <div className="flex flex-col items-center gap-2">
                          <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
                          <span>Loading support requests...</span>
                        </div>
                      </td>
                    </tr>
                  ) : filtered.length === 0 ? (
                    <tr>
                      <td colSpan={7} className="px-4 py-12 text-center text-text-secondary">
                        <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" aria-hidden="true" />
                        <p className="font-semibold text-text-primary text-xs">No Support Requests</p>
                        <p className="mt-0.5 text-3xs">
                          {searchTerm || statusFilter !== "all"
                            ? "Adjust active search or status filters."
                            : "Submit a new support request using the button above."}
                        </p>
                      </td>
                    </tr>
                  ) : (
                    filtered.map((ticket) => (
                      <tr key={ticket.id} className="hover:bg-surface-hover/50 transition-colors h-9">
                        <td className="px-4 py-2 font-mono font-semibold text-brand-primary">
                          <Link
                            to={`/tickets/${ticket.id}`}
                            className="hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
                          >
                            {ticket.id.slice(0, 8)}...
                          </Link>
                        </td>
                        <td className="px-4 py-2">
                          <Link
                            to={`/tickets/${ticket.id}`}
                            className="font-medium text-text-primary hover:text-brand-primary block truncate max-w-xs md:max-w-md xl:max-w-xl focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
                          >
                            {ticket.title}
                          </Link>
                        </td>
                        <td className="px-4 py-2">
                          <span className="text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                            {CHANNEL_LABELS[ticket.sourceChannel] ?? ticket.sourceChannel}
                          </span>
                        </td>
                        <td className="px-4 py-2">
                          <div className="flex flex-wrap items-center gap-1">
                            {getStatusBadge(ticket.status)}
                            {ticket.pendingReason && (
                              <Badge variant="warning">
                                {formatPendingReasonLabel(ticket.pendingReason)}
                              </Badge>
                            )}
                          </div>
                        </td>
                        <td className="px-4 py-2 text-text-secondary truncate max-w-[120px]">
                          {ticket.reportedBy}
                        </td>
                        <td className="px-4 py-2 font-mono text-3xs text-text-secondary">
                          v{ticket.version}
                        </td>
                        <td className="px-4 py-2 text-3xs text-text-secondary whitespace-nowrap">
                          {new Date(ticket.createdAt).toLocaleString()}
                        </td>
                      </tr>
                    ))
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </>
      )}

      {/* Cursor Pagination Button (visible on both mobile < sm and desktop >= sm) */}
      {activeNextCursor && (
        <div className="rounded-lg border border-border-default bg-surface-pure p-2.5 text-center">
          <Button
            variant="outline"
            size="sm"
            onClick={() =>
              activeTab === "unassigned"
                ? loadUnassigned(activeNextCursor)
                : loadTickets(activeNextCursor)
            }
            isLoading={activeLoading}
            className="text-xs"
          >
            Load Next Page
          </Button>
        </div>
      )}
    </div>
  );
};
