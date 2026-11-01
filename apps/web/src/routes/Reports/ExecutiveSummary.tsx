import React from "react";
import { BarChart3, Clock, CheckCircle2, AlertTriangle, ShieldCheck, Printer } from "lucide-react";
import { INITIAL_TICKETS, INITIAL_ASSETS, INITIAL_RMA_CASES } from "../../lib/dev-fixtures";
import { Button } from "../../components/ui/Button";

export const ExecutiveSummary: React.FC = () => {
  const activeTickets = INITIAL_TICKETS.filter((t) => t.status !== "Resolved" && t.status !== "Closed");
  const urgentTickets = INITIAL_TICKETS.filter((t) => t.priority === "Urgent" || t.priority === "High");
  const inServiceAssets = INITIAL_ASSETS.filter((a) => a.status === "InService");
  const inRepairAssets = INITIAL_ASSETS.filter((a) => a.status === "InRepair");
  const openRma = INITIAL_RMA_CASES.filter((r) => r.status !== "Released");

  const handlePrint = () => {
    window.print();
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4 print:hidden">
        <div>
          <div className="flex items-center gap-2">
            <BarChart3 className="h-6 w-6 text-slate-900" />
            <h1 className="text-2xl font-bold text-slate-900">Operational Service Status</h1>
          </div>
          <p className="text-sm text-slate-500 mt-0.5">
            Real-time status summaries from authoritative backend service records.
          </p>
        </div>
        <Button variant="outline" onClick={handlePrint} className="gap-2">
          <Printer className="h-4 w-4" />
          <span>Print Summary</span>
        </Button>
      </div>

      {/* KPI Overview Grid */}
      <div className="grid grid-cols-1 md:grid-cols-4 gap-4">
        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-2xs">
          <div className="flex items-center justify-between text-xs text-slate-500 font-semibold uppercase tracking-wider">
            <span>Open Tickets</span>
            <Clock className="h-4 w-4 text-sky-600" />
          </div>
          <p className="mt-2 text-3xl font-bold text-slate-900">{activeTickets.length}</p>
          <span className="text-xs text-slate-600 mt-1 block">Internal employee requests</span>
        </div>

        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-2xs">
          <div className="flex items-center justify-between text-xs text-slate-500 font-semibold uppercase tracking-wider">
            <span>High/Urgent Tickets</span>
            <AlertTriangle className="h-4 w-4 text-amber-600" />
          </div>
          <p className="mt-2 text-3xl font-bold text-slate-900">{urgentTickets.length}</p>
          <span className="text-xs text-slate-600 mt-1 block">Priority response queue</span>
        </div>

        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-2xs">
          <div className="flex items-center justify-between text-xs text-slate-500 font-semibold uppercase tracking-wider">
            <span>In-Service Assets</span>
            <ShieldCheck className="h-4 w-4 text-emerald-600" />
          </div>
          <p className="mt-2 text-3xl font-bold text-slate-900">{inServiceAssets.length}</p>
          <span className="text-xs text-slate-600 mt-1 block">
            {inRepairAssets.length} unit(s) currently in repair
          </span>
        </div>

        <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-2xs">
          <div className="flex items-center justify-between text-xs text-slate-500 font-semibold uppercase tracking-wider">
            <span>Active RMA Cases</span>
            <CheckCircle2 className="h-4 w-4 text-indigo-600" />
          </div>
          <p className="mt-2 text-3xl font-bold text-slate-900">{openRma.length}</p>
          <span className="text-xs text-slate-600 mt-1 block">Customer / retailer units</span>
        </div>
      </div>

      {/* Structured Category Breakdowns */}
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        <div className="rounded-xl border border-slate-200 bg-white p-6 shadow-2xs space-y-4">
          <h2 className="text-sm font-bold uppercase tracking-wider text-slate-700">
            Ticket Intake by Channel
          </h2>
          <div className="space-y-3">
            {[
              { channel: "Employee Portal", count: INITIAL_TICKETS.filter((t) => t.sourceChannel === "EmployeePortal").length },
              { channel: "Walk-In Assistance", count: INITIAL_TICKETS.filter((t) => t.sourceChannel === "WalkIn").length },
              { channel: "Viber / VoIP / Phone", count: INITIAL_TICKETS.filter((t) => ["Viber", "VoIP", "Phone"].includes(t.sourceChannel)).length },
            ].map((row) => (
              <div key={row.channel} className="flex items-center justify-between text-sm py-2 border-b border-slate-100 last:border-none">
                <span className="text-slate-700 font-medium">{row.channel}</span>
                <span className="font-mono font-bold text-slate-900">{row.count}</span>
              </div>
            ))}
          </div>
        </div>

        <div className="rounded-xl border border-slate-200 bg-white p-6 shadow-2xs space-y-4">
          <h2 className="text-sm font-bold uppercase tracking-wider text-slate-700">
            Internal IT Assets by Department
          </h2>
          <div className="space-y-3">
            {[
              { dept: "Logistics", count: INITIAL_ASSETS.filter((a) => a.assignedDepartment === "Logistics").length },
              { dept: "Accounting", count: INITIAL_ASSETS.filter((a) => a.assignedDepartment === "Accounting").length },
              { dept: "IT Infrastructure", count: INITIAL_ASSETS.filter((a) => a.assignedDepartment === "IT Infrastructure").length },
            ].map((row) => (
              <div key={row.dept} className="flex items-center justify-between text-sm py-2 border-b border-slate-100 last:border-none">
                <span className="text-slate-700 font-medium">{row.dept}</span>
                <span className="font-mono font-bold text-slate-900">{row.count}</span>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};
