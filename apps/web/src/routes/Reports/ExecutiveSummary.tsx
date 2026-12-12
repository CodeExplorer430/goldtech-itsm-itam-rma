import React, { useState, useEffect, useCallback } from "react";
import {
  BarChart3,
  Clock,
  CheckCircle2,
  AlertTriangle,
  ShieldCheck,
  Printer,
  RefreshCw,
  AlertCircle,
} from "lucide-react";
import { Ticket } from "../../lib/types";
import { ApiError, formatApiError } from "../../lib/api-client";
import { computeSummaryMetrics, fetchBoundedTickets } from "../../lib/summary";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Button } from "../../components/ui/Button";

export interface ExecutiveSummaryProps {
  initialTickets?: Ticket[];
}

export const ExecutiveSummary: React.FC<ExecutiveSummaryProps> = ({
  initialTickets,
}) => {
  const [tickets, setTickets] = useState<Ticket[]>(initialTickets ?? []);
  const [pagesFetched, setPagesFetched] = useState(initialTickets ? 1 : 0);
  const [isTruncated, setIsTruncated] = useState(false);
  const [isLoading, setIsLoading] = useState(initialTickets === undefined);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const fetchSummary = useCallback(async (silent = false) => {
    if (!silent) {
      setIsLoading(true);
      setErrorMessage(null);
    }
    try {
      const result = await fetchBoundedTickets();
      setTickets(result.tickets);
      setPagesFetched(result.pagesFetched);
      setIsTruncated(result.truncated);
      setErrorMessage(null);
    } catch (err) {
      if (!silent) {
        setTickets([]);
        setPagesFetched(0);
        setIsTruncated(false);
        if (err instanceof ApiError) {
          if (err.status === 401) {
            setErrorMessage(
              "Your session expired. Please sign in again to view the summary."
            );
          } else if (err.status === 403) {
            setErrorMessage(
              formatApiError(
                err,
                "You do not have permission to view this summary."
              )
            );
          } else {
            setErrorMessage(
              formatApiError(
                err,
                "Could not load the service summary right now."
              )
            );
          }
        } else {
          setErrorMessage(
            "Could not reach the server to load the service summary."
          );
        }
      }
    } finally {
      if (!silent) {
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    fetchSummary();
  }, [fetchSummary]);

  useAutoRefresh(() => fetchSummary(true), {
    intervalMs: 60000,
    enabled: !isLoading,
  });

  const metrics = computeSummaryMetrics(tickets, errorMessage);

  return (
    <div className="space-y-4">
      {/* Print-Only Official Document Header */}
      <div className="hidden print:block border-b-2 border-black pb-3 text-center space-y-1">
        <h1 className="text-sm font-black uppercase tracking-widest text-black">
          Goldtech International Distributors, Inc.
        </h1>
        <p className="text-3xs uppercase tracking-wider text-black">
          Support Request Summary Report &bull; Generated:{" "}
          {new Date().toLocaleString()}
        </p>
      </div>

      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 print:hidden">
        <div>
          <div className="flex items-center gap-2">
            <BarChart3 className="h-5 w-5 text-brand-primary" />
            <h1 className="text-xl font-bold text-text-primary">Service Summary</h1>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Based on {tickets.length} recent support request{tickets.length === 1 ? "" : "s"}
            {pagesFetched > 1 ? ` (${pagesFetched} batches loaded)` : ""}
            {isTruncated ? "; showing latest batch limit" : ""}.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => void fetchSummary()}
            isLoading={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className="h-3 w-3" />
            <span>Refresh</span>
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={() => window.print()}
            disabled={!metrics}
            className="gap-1.5 bg-brand-primary"
          >
            <Printer className="h-3.5 w-3.5" />
            <span>Print Summary</span>
          </Button>
        </div>
      </div>

      {errorMessage ? (
        <div
          role="alert"
          className="rounded-xl border border-status-danger/30 bg-status-danger/10 p-5 text-xs text-status-danger space-y-3"
        >
          <div className="flex items-start justify-between gap-3">
            <div className="flex items-start gap-2">
              <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
              <div>
                <p className="font-semibold">Summary Unavailable</p>
                <p className="mt-1">{errorMessage}</p>
              </div>
            </div>
            <Button variant="outline" size="sm" onClick={() => void fetchSummary()}>
              Retry
            </Button>
          </div>
          <p className="text-3xs text-text-secondary">
            Counts are hidden while the server is unreachable or your account is not authorized so incomplete numbers are never shown as live totals.
          </p>
        </div>
      ) : isLoading && tickets.length === 0 ? (
        <div className="rounded-xl border border-border-default bg-surface-pure p-10 text-center">
          <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
          <p className="mt-2 text-xs text-text-secondary">Loading service summary...</p>
        </div>
      ) : metrics ? (
        <>
          {/* Summary Grid */}
          <div className="grid grid-cols-2 md:grid-cols-4 gap-3">
            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Open Requests</span>
                <Clock className="h-3.5 w-3.5 text-brand-primary" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.open}
              </p>
              <span className="text-3xs text-text-secondary">Waiting for assignment</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>In Progress</span>
                <AlertTriangle className="h-3.5 w-3.5 text-status-warning" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.inProgress}
              </p>
              <span className="text-3xs text-text-secondary">Assigned to a technician</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Resolved</span>
                <CheckCircle2 className="h-3.5 w-3.5 text-status-success" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.resolved}
              </p>
              <span className="text-3xs text-text-secondary">Waiting for requester confirmation</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Closed</span>
                <ShieldCheck className="h-3.5 w-3.5 text-text-secondary" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.closed}
              </p>
              <span className="text-3xs text-text-secondary">Completed</span>
            </div>
          </div>

          {/* Channel Breakdown */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
              How Requests Arrived
            </h2>
            <div className="grid grid-cols-2 sm:grid-cols-5 gap-3 text-xs">
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Web
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.Web}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Phone
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.Phone}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Viber
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.Viber}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Walk-In
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.WalkIn}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  VoIP
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.VoIP}
                </span>
              </div>
            </div>
          </div>
        </>
      ) : null}
    </div>
  );
};
