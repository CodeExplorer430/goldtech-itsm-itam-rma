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
import { Button } from "../../components/ui/Button";

export const ExecutiveSummary: React.FC = () => {
  const [tickets, setTickets] = useState<Ticket[]>([]);
  const [pagesFetched, setPagesFetched] = useState(0);
  const [isTruncated, setIsTruncated] = useState(false);
  const [isLoading, setIsLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const fetchSummary = useCallback(async () => {
    setIsLoading(true);
    setErrorMessage(null);
    try {
      const result = await fetchBoundedTickets();
      setTickets(result.tickets);
      setPagesFetched(result.pagesFetched);
      setIsTruncated(result.truncated);
    } catch (err) {
      setTickets([]);
      setPagesFetched(0);
      setIsTruncated(false);
      if (err instanceof ApiError) {
        if (err.status === 401) {
          setErrorMessage(
            "Authentication required (HTTP 401). Ticket metrics are unavailable."
          );
        } else if (err.status === 403) {
          setErrorMessage(
            formatApiError(
              err,
              "Permission denied (HTTP 403). Ticket metrics are unavailable."
            )
          );
        } else {
          setErrorMessage(
            formatApiError(
              err,
              "Failed to load operational metrics from authoritative API. Ticket metrics unavailable."
            )
          );
        }
      } else {
        setErrorMessage(
          "Failed to load operational metrics from authoritative API. Ticket metrics unavailable."
        );
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    fetchSummary();
  }, [fetchSummary]);

  const metrics = computeSummaryMetrics(tickets, errorMessage);

  return (
    <div className="space-y-4">
      {/* Print-Only Official Document Header */}
      <div className="hidden print:block border-b-2 border-black pb-3 text-center space-y-1">
        <h1 className="text-sm font-black uppercase tracking-widest text-black">
          Goldtech International Distributors, Inc.
        </h1>
        <p className="text-3xs uppercase tracking-wider text-black">
          Helpdesk &amp; IT Service Operational Metrics Report &bull; Generated:{" "}
          {new Date().toLocaleString()}
        </p>
      </div>

      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 print:hidden">
        <div>
          <div className="flex items-center gap-2">
            <BarChart3 className="h-5 w-5 text-brand-primary" />
            <h1 className="text-xl font-bold text-text-primary">Operational Service Metrics</h1>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Operational metrics aggregated via bounded cursor pagination ({tickets.length} records
            {pagesFetched > 0 ? ` across ${pagesFetched} page${pagesFetched > 1 ? "s" : ""}` : ""}
            {isTruncated ? "; pagination cap reached" : ""}).
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={fetchSummary}
            isLoading={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className="h-3 w-3" />
            <span>Sync Metrics</span>
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={() => window.print()}
            disabled={!metrics}
            className="gap-1.5 bg-brand-primary"
          >
            <Printer className="h-3.5 w-3.5" />
            <span>Print Report</span>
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
                <p className="font-semibold">Operational Metrics Unavailable</p>
                <p className="mt-1">{errorMessage}</p>
              </div>
            </div>
            <Button variant="outline" size="sm" onClick={fetchSummary}>
              Retry
            </Button>
          </div>
          <p className="text-3xs text-text-secondary">
            KPI counts are hidden while the authoritative API is unreachable or unauthorized so partial/zero figures are never mistaken for live data.
          </p>
        </div>
      ) : isLoading && tickets.length === 0 ? (
        <div className="rounded-xl border border-border-default bg-surface-pure p-10 text-center">
          <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
          <p className="mt-2 text-xs text-text-secondary">Aggregating service metrics...</p>
        </div>
      ) : metrics ? (
        <>
          {/* KPI Grid */}
          <div className="grid grid-cols-2 md:grid-cols-4 gap-3">
            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Open Tickets</span>
                <Clock className="h-3.5 w-3.5 text-brand-primary" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.open}
              </p>
              <span className="text-3xs text-text-secondary">Awaiting technician triage</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>In Service / Active</span>
                <AlertTriangle className="h-3.5 w-3.5 text-status-warning" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.inProgress}
              </p>
              <span className="text-3xs text-text-secondary">Active technician assignment</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Resolved</span>
                <CheckCircle2 className="h-3.5 w-3.5 text-status-success" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.resolved}
              </p>
              <span className="text-3xs text-text-secondary">Pending requester confirmation</span>
            </div>

            <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
              <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
                <span>Closed</span>
                <ShieldCheck className="h-3.5 w-3.5 text-text-secondary" />
              </div>
              <p className="mt-1.5 text-2xl font-bold text-text-primary tabular-nums">
                {metrics.closed}
              </p>
              <span className="text-3xs text-text-secondary">Verified complete</span>
            </div>
          </div>

          {/* Channel Distribution */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
              Intake Source Channel Distribution
            </h2>
            <div className="grid grid-cols-2 sm:grid-cols-5 gap-3 text-xs">
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Web Portal
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.Web}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Phone Intake
                </span>
                <span className="text-lg font-bold text-text-primary mt-1 block tabular-nums">
                  {metrics.channels.Phone}
                </span>
              </div>
              <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
                <span className="text-3xs uppercase font-semibold text-text-secondary block">
                  Viber Message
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
                  VoIP Telephony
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
