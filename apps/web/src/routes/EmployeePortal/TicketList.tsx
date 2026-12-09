import React, { useState, useEffect, useCallback } from "react";
import { Link } from "react-router-dom";
import { PlusCircle, Search, Filter, RefreshCw, AlertCircle, Inbox, ChevronRight } from "lucide-react";
import { Ticket, TicketStatus, TicketListResponse } from "../../lib/types";
import { apiClient, ApiError } from "../../lib/api-client";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const TicketList: React.FC = () => {
  const [tickets, setTickets] = useState<Ticket[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const [statusFilter, setStatusFilter] = useState<string>("all");
  const [searchTerm, setSearchTerm] = useState("");

  const loadTickets = useCallback(async (cursor?: string) => {
    setIsLoading(true);
    setErrorMsg(null);
    try {
      const queryParams = new URLSearchParams({ limit: "25" });
      if (cursor) queryParams.set("cursor", cursor);

      const res = await apiClient<TicketListResponse>(`/api/v1/tickets?${queryParams.toString()}`);
      if (cursor) {
        setTickets((prev) => [...prev, ...res.data.items]);
      } else {
        setTickets(res.data.items);
      }
      setNextCursor(res.data.nextCursor);
    } catch (err) {
      if (err instanceof ApiError) {
        setErrorMsg(err.problem.detail || err.problem.title);
      } else {
        setErrorMsg("Failed to communicate with backend ticket service.");
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    loadTickets();
  }, [loadTickets]);

  const filtered = tickets.filter((t) => {
    const matchesStatus = statusFilter === "all" || t.status === statusFilter;
    const matchesSearch =
      t.title.toLowerCase().includes(searchTerm.toLowerCase()) ||
      t.id.toLowerCase().includes(searchTerm.toLowerCase()) ||
      t.reportedBy.toLowerCase().includes(searchTerm.toLowerCase());
    return matchesStatus && matchesSearch;
  });

  const getStatusBadge = (status: TicketStatus) => {
    switch (status) {
      case "Open":
        return <Badge variant="info">Open</Badge>;
      case "Assigned":
        return <Badge variant="warning">Assigned</Badge>;
      case "InProgress":
        return <Badge variant="warning">In Progress</Badge>;
      case "Resolved":
        return <Badge variant="success">Resolved</Badge>;
      case "Closed":
        return <Badge variant="neutral">Closed</Badge>;
      default:
        return <Badge variant="default">{status}</Badge>;
    }
  };

  return (
    <div className="space-y-4">
      {/* Page Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <h1 className="text-lg sm:text-xl font-bold text-text-primary">Service Request Queue</h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Resource-scoped operational tickets retrieved directly from ASP.NET Core API.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => loadTickets()}
            disabled={isLoading}
            className="gap-1.5 focus:outline-none focus:ring-2 focus:ring-focus-ring"
            title="Refresh queue"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${isLoading ? "animate-spin" : ""}`} />
            <span>Sync</span>
          </Button>
          <Link to="/tickets/new">
            <Button
              variant="primary"
              size="sm"
              className="gap-1.5 bg-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              <PlusCircle className="h-3.5 w-3.5" />
              <span>Create Request</span>
            </Button>
          </Link>
        </div>
      </div>

      {errorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{errorMsg}</div>
        </div>
      )}

      {/* Filter & Search Bar */}
      <div className="flex flex-col sm:flex-row items-center gap-2 bg-surface-pure p-2 rounded-lg border border-border-default shadow-2xs">
        <div className="relative flex-1 w-full">
          <Search className="absolute left-2.5 top-2 h-3.5 w-3.5 text-text-secondary" />
          <input
            type="text"
            aria-label="Search support tickets"
            placeholder="Search tickets by ID, title, or reporter..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full pl-8 pr-3 py-1 text-xs rounded-md border border-border-default bg-canvas focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
        </div>
        <div className="flex items-center gap-1.5 w-full sm:w-auto">
          <Filter className="h-3.5 w-3.5 text-text-secondary shrink-0" />
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            aria-label="Filter tickets by status"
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
      </div>

      {/* Mobile Card List (< sm screens) */}
      <div className="block sm:hidden space-y-2.5">
        {isLoading && tickets.length === 0 ? (
          <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
            <div className="flex flex-col items-center gap-2">
              <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
              <span className="text-xs">Loading ticket records...</span>
            </div>
          </div>
        ) : filtered.length === 0 ? (
          <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
            <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" />
            <p className="font-semibold text-text-primary text-xs">No Tickets in Queue</p>
            <p className="mt-0.5 text-3xs">
              {searchTerm || statusFilter !== "all"
                ? "Adjust active search or status filters."
                : "Submit a new IT request using the button above."}
            </p>
          </div>
        ) : (
          filtered.map((ticket) => (
            <Link
              key={ticket.id}
              to={`/tickets/${ticket.id}`}
              className="block rounded-lg border border-border-default bg-surface-pure p-3 shadow-2xs hover:border-brand-primary transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              <div className="flex items-center justify-between gap-2 mb-1.5">
                <span className="font-mono text-xs font-semibold text-brand-primary">
                  {ticket.id.slice(0, 8)}...
                </span>
                {getStatusBadge(ticket.status)}
              </div>
              <h2 className="text-xs font-semibold text-text-primary line-clamp-2 mb-2">
                {ticket.title}
              </h2>
              <div className="flex items-center justify-between text-3xs text-text-secondary border-t border-border-default/60 pt-2">
                <div className="flex items-center gap-2">
                  <span className="font-mono px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                    {ticket.sourceChannel}
                  </span>
                  <span>{ticket.reportedBy}</span>
                </div>
                <div className="flex items-center gap-1 text-brand-primary font-medium">
                  <span>View</span>
                  <ChevronRight className="h-3 w-3" />
                </div>
              </div>
            </Link>
          ))
        )}
      </div>

      {/* Stitch High-Density Data Table (>= sm screens) */}
      <div className="hidden sm:block rounded-lg border border-border-default bg-surface-pure overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-xs text-text-primary">
            <thead className="bg-surface-secondary border-b border-border-default text-3xs uppercase font-bold text-text-secondary h-8">
              <tr>
                <th scope="col" className="px-4 py-2 font-semibold">Ticket ID</th>
                <th scope="col" className="px-4 py-2 font-semibold">Title</th>
                <th scope="col" className="px-4 py-2 font-semibold">Channel</th>
                <th scope="col" className="px-4 py-2 font-semibold">Status</th>
                <th scope="col" className="px-4 py-2 font-semibold">Reported By</th>
                <th scope="col" className="px-4 py-2 font-semibold">Version</th>
                <th scope="col" className="px-4 py-2 font-semibold">Created (UTC)</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border-default">
              {isLoading && tickets.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-4 py-12 text-center text-text-secondary">
                    <div className="flex flex-col items-center gap-2">
                      <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
                      <span>Loading authenticated ticket records...</span>
                    </div>
                  </td>
                </tr>
              ) : filtered.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-4 py-12 text-center text-text-secondary">
                    <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" />
                    <p className="font-semibold text-text-primary text-xs">No Tickets in Queue</p>
                    <p className="mt-0.5 text-3xs">
                      {searchTerm || statusFilter !== "all"
                        ? "Adjust active search or status filters."
                        : "Submit a new IT request using the button above."}
                    </p>
                  </td>
                </tr>
              ) : (
                filtered.map((ticket) => (
                  <tr key={ticket.id} className="hover:bg-canvas transition-colors h-9">
                    <td className="px-4 py-2 font-mono font-semibold text-brand-primary">
                      <Link to={`/tickets/${ticket.id}`} className="hover:underline focus:outline-none focus:ring-1 focus:ring-focus-ring rounded">
                        {ticket.id.slice(0, 8)}...
                      </Link>
                    </td>
                    <td className="px-4 py-2">
                      <Link
                        to={`/tickets/${ticket.id}`}
                        className="font-medium text-text-primary hover:text-brand-primary block truncate max-w-sm focus:outline-none focus:ring-1 focus:ring-focus-ring rounded"
                      >
                        {ticket.title}
                      </Link>
                    </td>
                    <td className="px-4 py-2">
                      <span className="font-mono text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                        {ticket.sourceChannel}
                      </span>
                    </td>
                    <td className="px-4 py-2">{getStatusBadge(ticket.status)}</td>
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

        {/* Cursor Pagination Button */}
        {nextCursor && (
          <div className="p-2 border-t border-border-default bg-canvas text-center">
            <Button
              variant="outline"
              size="sm"
              onClick={() => loadTickets(nextCursor)}
              isLoading={isLoading}
              className="text-xs"
            >
              Load Next Page
            </Button>
          </div>
        )}
      </div>
    </div>
  );
};
