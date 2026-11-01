import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { PhoneCall, ShieldAlert, CheckCircle, Send } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { IntakeChannel } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { Alert } from "../../components/ui/Alert";

export const ManualIntakeForm: React.FC = () => {
  const navigate = useNavigate();
  const { canEnterManualIntake, session } = useAuth();

  const [channel, setChannel] = useState<IntakeChannel>("Viber");
  const [callerName, setCallerName] = useState("");
  const [callerDepartment, setCallerDepartment] = useState("");
  const [callerContact, setCallerContact] = useState("");
  const [title, setTitle] = useState("");
  const [category, setCategory] = useState("Hardware");
  const [priority, setPriority] = useState<"Low" | "Medium" | "High" | "Urgent">("Medium");
  const [description, setDescription] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submittedId, setSubmittedId] = useState<string | null>(null);

  if (!canEnterManualIntake) {
    return (
      <div className="max-w-2xl mx-auto py-12">
        <Alert type="error" title="Restricted Administrative Function">
          Technician-assisted intake is restricted to authorized IT personnel. Please switch to an IT Technician or Supervisor role to access this screen.
        </Alert>
      </div>
    );
  }

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setIsSubmitting(true);

    setTimeout(() => {
      setIsSubmitting(false);
      setSubmittedId(`TKT-2026-${Math.floor(10000 + Math.random() * 90000)}`);
    }, 600);
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6">
      <div>
        <div className="flex items-center gap-2">
          <PhoneCall className="h-6 w-6 text-slate-900" />
          <h1 className="text-2xl font-bold text-slate-900">Technician-Assisted Service Intake</h1>
        </div>
        <p className="text-sm text-slate-500 mt-1">
          Register service requests received informally via phone call, VoIP, Viber message, or walk-in inquiry.
        </p>
      </div>

      <Alert type="info" title="Intake Auditability Protocol">
        Intake records the exact source channel and submitting technician ({session.displayName}). No external Viber API bots or unofficial automation are used in this pilot.
      </Alert>

      {submittedId ? (
        <div className="rounded-2xl border border-emerald-200 bg-emerald-50/50 p-8 text-center space-y-4">
          <CheckCircle className="mx-auto h-12 w-12 text-emerald-600" />
          <h2 className="text-xl font-bold text-slate-900">Assisted Request Registered Successfully</h2>
          <p className="text-sm text-slate-600 font-mono">Reference Ticket: {submittedId}</p>
          <div className="flex justify-center gap-3 pt-4">
            <Button variant="secondary" onClick={() => setSubmittedId(null)}>
              Register Another Request
            </Button>
            <Button variant="primary" onClick={() => navigate("/")}>
              View Ticket Queue
            </Button>
          </div>
        </div>
      ) : (
        <form onSubmit={handleSubmit} className="space-y-6 rounded-2xl border border-slate-200 bg-white p-8 shadow-xs">
          {/* Channel Selector */}
          <div>
            <label className="block text-sm font-semibold text-slate-800 mb-2">
              Communication Intake Channel <span className="text-rose-500">*</span>
            </label>
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
              {(["Viber", "Phone", "VoIP", "WalkIn"] as IntakeChannel[]).map((c) => (
                <button
                  type="button"
                  key={c}
                  onClick={() => setChannel(c)}
                  className={`flex flex-col items-center justify-center p-3 rounded-xl border text-xs font-semibold transition-colors cursor-pointer ${
                    channel === c
                      ? "border-slate-900 bg-slate-900 text-white shadow-2xs"
                      : "border-slate-200 bg-slate-50 text-slate-700 hover:bg-slate-100"
                  }`}
                >
                  <span>{c === "WalkIn" ? "Walk-In" : c}</span>
                </button>
              ))}
            </div>
          </div>

          {/* Caller / Requester Details */}
          <div className="rounded-xl border border-slate-200 bg-slate-50/50 p-5 space-y-4">
            <h3 className="text-xs font-bold uppercase tracking-wider text-slate-500">
              Requester Information (As Reported)
            </h3>
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Employee Name <span className="text-rose-500">*</span>
                </label>
                <input
                  type="text"
                  required
                  placeholder="e.g. Maria Santos"
                  value={callerName}
                  onChange={(e) => setCallerName(e.target.value)}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Department <span className="text-rose-500">*</span>
                </label>
                <input
                  type="text"
                  required
                  placeholder="e.g. Logistics"
                  value={callerDepartment}
                  onChange={(e) => setCallerDepartment(e.target.value)}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Contact / Ext
                </label>
                <input
                  type="text"
                  placeholder="e.g. Ext 204 / Viber"
                  value={callerContact}
                  onChange={(e) => setCallerContact(e.target.value)}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
                />
              </div>
            </div>
          </div>

          {/* Ticket Subject */}
          <div>
            <label className="block text-sm font-semibold text-slate-800 mb-1.5">
              Incident Summary / Title <span className="text-rose-500">*</span>
            </label>
            <input
              type="text"
              required
              placeholder="e.g. Scanner cable frayed, barcode reader unpowered"
              value={title}
              onChange={(e) => setTitle(e.target.value)}
              className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>

          {/* Category & Priority */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div>
              <label className="block text-sm font-semibold text-slate-800 mb-1.5">Category</label>
              <select
                value={category}
                onChange={(e) => setCategory(e.target.value)}
                className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
              >
                <option value="Hardware">Hardware / Peripheral</option>
                <option value="Software">ERP / Operating System</option>
                <option value="Network">Local Subnet / Wi-Fi</option>
                <option value="Access">Password / Account Reset</option>
                <option value="Other">Other</option>
              </select>
            </div>
            <div>
              <label className="block text-sm font-semibold text-slate-800 mb-1.5">Priority</label>
              <select
                value={priority}
                onChange={(e) => setPriority(e.target.value as "Low" | "Medium" | "High" | "Urgent")}
                className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
              >
                <option value="Low">Low</option>
                <option value="Medium">Medium</option>
                <option value="High">High</option>
                <option value="Urgent">Urgent</option>
              </select>
            </div>
          </div>

          {/* Detailed Observations */}
          <div>
            <label className="block text-sm font-semibold text-slate-800 mb-1.5">
              Caller Narrative & Observed Symptoms <span className="text-rose-500">*</span>
            </label>
            <textarea
              required
              rows={4}
              placeholder="Record the employee's verbatim report and any initial guidance provided..."
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              className="w-full rounded-xl border border-slate-300 p-4 text-sm leading-relaxed focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>

          <div className="flex items-center justify-between pt-4 border-t border-slate-100">
            <span className="text-xs text-slate-600 flex items-center gap-1.5">
              <ShieldAlert className="h-4 w-4 text-slate-400" />
              <span>Assisted intake will be attributed to technician audit log.</span>
            </span>
            <Button type="submit" variant="primary" isLoading={isSubmitting} className="gap-2">
              <Send className="h-4 w-4" />
              <span>Record Assisted Request</span>
            </Button>
          </div>
        </form>
      )}
    </div>
  );
};
