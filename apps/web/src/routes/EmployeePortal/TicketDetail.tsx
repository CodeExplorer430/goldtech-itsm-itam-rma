import React from "react";
import { useParams, Link } from "react-router-dom";
import { ArrowLeft, Clock, User, Building, HardDrive, CheckCircle2 } from "lucide-react";
import { INITIAL_TICKETS } from "../../lib/dev-fixtures";
import { Badge } from "../../components/ui/Badge";
import { Alert } from "../../components/ui/Alert";

export const TicketDetail: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const ticket = INITIAL_TICKETS.find((t) => t.id === id) || INITIAL_TICKETS[0];

  return (
    <div className="max-w-4xl mx-auto space-y-6">
      <div className="flex items-center justify-between">
        <Link to="/" className="inline-flex items-center gap-2 text-sm font-medium text-slate-500 hover:text-slate-900">
          <ArrowLeft className="h-4 w-4" />
          <span>Back to Requests</span>
        </Link>
        <span className="text-xs text-slate-600 font-mono">ID: {ticket.id}</span>
      </div>

      {/* Ticket Header Card */}
      <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-2xs space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-3">
            <span className="font-mono text-xl font-bold text-slate-900">{ticket.ticketNumber}</span>
            <Badge variant={ticket.status === "Resolved" ? "success" : ticket.status === "InProgress" ? "warning" : "info"}>
              {ticket.status}
            </Badge>
            <Badge variant={ticket.priority === "Urgent" ? "danger" : ticket.priority === "High" ? "warning" : "default"}>
              {ticket.priority} Priority
            </Badge>
          </div>
          <div className="flex items-center gap-2 text-xs text-slate-600">
            <Clock className="h-3.5 w-3.5" />
            <span>Submitted {new Date(ticket.createdAt).toLocaleString()}</span>
          </div>
        </div>

        <h1 className="text-2xl font-bold text-slate-900">{ticket.title}</h1>

        <div className="grid grid-cols-2 sm:grid-cols-4 gap-4 pt-4 border-t border-slate-100 text-xs">
          <div>
            <span className="text-slate-600 block">Reported By</span>
            <div className="flex items-center gap-1.5 font-semibold text-slate-900 mt-0.5">
              <User className="h-3.5 w-3.5 text-slate-400" />
              <span>{ticket.reportedBy}</span>
            </div>
          </div>
          <div>
            <span className="text-slate-600 block">Department</span>
            <div className="flex items-center gap-1.5 font-semibold text-slate-900 mt-0.5">
              <Building className="h-3.5 w-3.5 text-slate-400" />
              <span>{ticket.department}</span>
            </div>
          </div>
          <div>
            <span className="text-slate-600 block">Category</span>
            <div className="flex items-center gap-1.5 font-semibold text-slate-900 mt-0.5">
              <HardDrive className="h-3.5 w-3.5 text-slate-400" />
              <span>{ticket.category}</span>
            </div>
          </div>
          <div>
            <span className="text-slate-600 block">Assigned Technician</span>
            <span className="font-semibold text-slate-900 mt-0.5 block">
              {ticket.assignedTechnician || "Unassigned (Triage in progress)"}
            </span>
          </div>
        </div>
      </div>

      {/* Description Section */}
      <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-2xs space-y-3">
        <h2 className="text-base font-bold text-slate-900">Incident Narrative & Symptoms</h2>
        <div className="rounded-xl bg-slate-50 p-4 text-sm leading-relaxed text-slate-800 whitespace-pre-wrap font-sans">
          {ticket.description}
        </div>
      </div>

      {/* Technician Worklog & Resolution (Read-only on Web, owned by WPF) */}
      <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-2xs space-y-4">
        <div className="flex items-center justify-between">
          <h2 className="text-base font-bold text-slate-900">Technical Worklog & Resolution Record</h2>
          <span className="text-xs text-slate-600">Authority: WPF Service Workbench</span>
        </div>

        {ticket.status === "Resolved" ? (
          <Alert type="success" title="Case Resolved">
            {ticket.resolutionNotes || "Issue investigated and resolved according to standard IT procedures."}
          </Alert>
        ) : (
          <div className="rounded-xl border border-dashed border-slate-200 p-6 text-center text-xs text-slate-600">
            <CheckCircle2 className="mx-auto h-8 w-8 text-slate-300 mb-2" />
            <p className="font-semibold text-slate-700">Diagnosis and Resolution in Progress</p>
            <p className="mt-1">
              Field inspection notes and workstation repair actions are documented by assigned technicians via desktop workbench.
            </p>
          </div>
        )}
      </div>
    </div>
  );
};
