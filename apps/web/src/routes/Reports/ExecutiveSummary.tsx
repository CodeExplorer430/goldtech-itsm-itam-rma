import React, { useState, useEffect } from "react";
import { BarChart3, Clock, CheckCircle2, AlertTriangle, ShieldCheck, Printer, RefreshCw } from "lucide-react";
import { Ticket, TicketListResponse } from "../../lib/types";
import { apiClient } from "../../lib/api-client";
import { Button } from "../../components/ui/Button";

export const ExecutiveSummary: React.FC = () => {
  const [tickets, setTickets] = useState<Ticket[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const fetchSummary = async () => {
    setIsLoading(true);
    setErrorMessage(null);
    try {
      const res = await apiClient<TicketListResponse>("/api/v1/tickets?limit=100");
      setTickets(res.data.items);
    } catch {
      setTickets([]);
      setErrorMessage("Failed to load operational metrics from authoritative API. Ticket metrics unavailable.");
    } finally {
      setIsLoading(false);
    }
  };

  useEffect(() => {
    fetchSummary();
  }, []);

  const openTickets = tickets.filter((t) => t.status === "Open");
  const inProgressTickets = tickets.filter((t) => t.status === "InProgress" || t.status === "Assigned");
  const resolvedTickets = tickets.filter((t) => t.status === "Resolved");
  const closedTickets = tickets.filter((t) => t.status === "Closed");

  const webCount = tickets.filter((t) => t.sourceChannel === "Web").length;
  const phoneCount = tickets.filter((t) => t.sourceChannel === "Phone").length;
  const viberCount = tickets.filter((t) => t.sourceChannel === "Viber").length;
  const walkInCount = tickets.filter((t) => t.sourceChannel === "WalkIn").length;
  const voipCount = tickets.filter((t) => t.sourceChannel === "VoIP").length;

  return (
    <div className="space-y-4">
      {/* Print-Only Official Document Header */}
      <div className="hidden print:block border-b-2 border-black pb-3 text-center space-y-1">
        <h1 className="text-sm font-black uppercase tracking-widest text-black">
          Goldtech International Distributors, Inc.
        </h1>
        <p className="text-3xs uppercase tracking-wider text-black">
          Helpdesk & IT Service Operational Metrics Report &bull; Generated: {new Date().toLocaleString()}
        </p>
      </div>

      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 print:hidden">
        <div>
          <div className="flex items-center gap-2">
            <BarChart3 className="h-5 w-5 text-brand-primary" />
            <h1 className="text-xl font-bold text-text-primary">Operational Service Metrics</h1>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Operational metrics aggregated from active PostgreSQL ticket records (first 100 entries).
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" size="sm" onClick={fetchSummary} isLoading={isLoading} className="gap-1.5">
            <RefreshCw className="h-3 w-3" />
            <span>Sync Metrics</span>
          </Button>
          <Button variant="primary" size="sm" onClick={() => window.print()} className="gap-1.5 bg-brand-primary">
            <Printer className="h-3.5 w-3.5" />
            <span>Print Report</span>
          </Button>
        </div>
      </div>

      {errorMessage && (
        <div className="rounded-lg border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger flex items-center justify-between">
          <span>{errorMessage}</span>
          <Button variant="outline" size="sm" onClick={fetchSummary}>Retry</Button>
        </div>
      )}

      {/* KPI Grid */}
      <div className="grid grid-cols-2 md:grid-cols-4 gap-3">
        <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
          <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
            <span>Open Tickets</span>
            <Clock className="h-3.5 w-3.5 text-brand-primary" />
          </div>
          <p className="mt-1.5 text-2xl font-bold text-text-primary">{openTickets.length}</p>
          <span className="text-3xs text-text-secondary">Awaiting technician triage</span>
        </div>

        <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
          <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
            <span>In Service / Active</span>
            <AlertTriangle className="h-3.5 w-3.5 text-status-warning" />
          </div>
          <p className="mt-1.5 text-2xl font-bold text-text-primary">{inProgressTickets.length}</p>
          <span className="text-3xs text-text-secondary">Active technician assignment</span>
        </div>

        <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
          <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
            <span>Resolved</span>
            <CheckCircle2 className="h-3.5 w-3.5 text-status-success" />
          </div>
          <p className="mt-1.5 text-2xl font-bold text-text-primary">{resolvedTickets.length}</p>
          <span className="text-3xs text-text-secondary">Pending requester confirmation</span>
        </div>

        <div className="rounded-xl border border-border-default bg-surface-pure p-4 shadow-2xs">
          <div className="flex items-center justify-between text-3xs text-text-secondary font-bold uppercase tracking-wider">
            <span>Closed</span>
            <ShieldCheck className="h-3.5 w-3.5 text-text-secondary" />
          </div>
          <p className="mt-1.5 text-2xl font-bold text-text-primary">{closedTickets.length}</p>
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
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Web Portal</span>
            <span className="text-lg font-bold text-text-primary mt-1 block">{webCount}</span>
          </div>
          <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Phone Intake</span>
            <span className="text-lg font-bold text-text-primary mt-1 block">{phoneCount}</span>
          </div>
          <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Viber Message</span>
            <span className="text-lg font-bold text-text-primary mt-1 block">{viberCount}</span>
          </div>
          <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
            <span className="text-3xs uppercase font-semibold text-text-secondary block">Walk-In</span>
            <span className="text-lg font-bold text-text-primary mt-1 block">{walkInCount}</span>
          </div>
          <div className="rounded-lg bg-canvas p-3 border border-border-default text-center">
            <span className="text-3xs uppercase font-semibold text-text-secondary block">VoIP Telephony</span>
            <span className="text-lg font-bold text-text-primary mt-1 block">{voipCount}</span>
          </div>
        </div>
      </div>
    </div>
  );
};
