import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { PhoneCall, ShieldAlert, CheckCircle, Send, AlertCircle } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { IntakeChannel, Ticket } from "../../lib/types";
import { Button } from "../../components/ui/Button";

export const ManualIntakeForm: React.FC = () => {
  const navigate = useNavigate();
  const { isSupervisor, isTechnician } = useAuth();
  const canIntake = isSupervisor || isTechnician;

  const [channel, setChannel] = useState<IntakeChannel>("Viber");
  const [requesterId, setRequesterId] = useState("");
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submittedTicket, setSubmittedTicket] = useState<Ticket | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [pendingKey, setPendingKey] = useState<PendingCommandKeyState | null>(null);

  if (!canIntake) {
    return (
      <div className="max-w-xl mx-auto py-12">
        <div className="rounded-xl border border-status-warning/30 bg-status-warning/5 p-6 text-center space-y-3">
          <ShieldAlert className="mx-auto h-8 w-8 text-status-warning" />
          <h2 className="text-sm font-bold text-text-primary">Operator Intake Permission Required</h2>
          <p className="text-xs text-text-secondary leading-relaxed">
            Per backend contract policy, recording manual requests on behalf of other employees or via non-Web channels (Phone, Viber, Walk-In, VoIP) is restricted to authenticated Technicians and Supervisors.
          </p>
          <div className="pt-2">
            <Button variant="outline" size="sm" onClick={() => navigate("/")}>
              Return to Ticket Queue
            </Button>
          </div>
        </div>
      </div>
    );
  }

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);

    if (!title.trim() || !description.trim()) {
      setErrorMsg("Title and description are required.");
      return;
    }

    const payload: {
      title: string;
      description: string;
      sourceChannel: IntakeChannel;
      requesterId?: string;
    } = {
      title: title.trim(),
      description: description.trim(),
      sourceChannel: channel,
    };

    if (requesterId.trim()) {
      payload.requesterId = requesterId.trim();
    }

    const fingerprint = buildCommandFingerprint("/api/v1/tickets", null, payload);
    const nextKeyState = resolvePendingCommandKey(pendingKey, fingerprint);
    setPendingKey(nextKeyState);

    setIsSubmitting(true);
    try {
      const res = await apiClient<Ticket>("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify(payload),
        idempotencyKey: nextKeyState.key,
      });

      setSubmittedTicket(res.data);
      setPendingKey(null);
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        setPendingKey(null);
      }
      if (err instanceof ApiError) {
        setErrorMsg(`[${err.code || "Error"}] ${err.problem.detail || err.problem.title}`);
      } else {
        setErrorMsg("Failed to communicate with the ticket creation endpoint.");
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="max-w-2xl mx-auto space-y-4">
      <div>
        <div className="flex items-center gap-2">
          <PhoneCall className="h-5 w-5 text-brand-primary" />
          <h1 className="text-lg font-bold text-text-primary">Operator-Assisted Service Intake</h1>
        </div>
        <p className="text-xs text-text-secondary mt-0.5">
          Record informal requests from phone, VoIP, Viber, or walk-in inquiries directly into the database.
        </p>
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

      {submittedTicket ? (
        <div className="rounded-xl border border-status-success/30 bg-status-success/5 p-6 text-center space-y-3">
          <CheckCircle className="mx-auto h-8 w-8 text-status-success" />
          <h2 className="text-sm font-bold text-text-primary">Ticket Successfully Registered in Monolith</h2>
          <p className="font-mono text-xs text-text-secondary">UUID: {submittedTicket.id}</p>
          <div className="flex justify-center gap-2 pt-2">
            <Button variant="secondary" size="sm" onClick={() => { setSubmittedTicket(null); setTitle(""); setDescription(""); setRequesterId(""); }}>
              Record Another
            </Button>
            <Button variant="primary" size="sm" onClick={() => navigate(`/tickets/${submittedTicket.id}`)}>
              View Created Ticket
            </Button>
          </div>
        </div>
      ) : (
        <form onSubmit={handleSubmit} className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs">
          {/* Channel Selector */}
          <div>
            <span
              id="manual-intake-channel-label"
              className="block text-xs font-semibold text-text-primary mb-1.5"
            >
              Intake Channel <span className="text-status-danger">*</span>
            </span>
            <div
              role="group"
              aria-labelledby="manual-intake-channel-label"
              className="grid grid-cols-4 gap-2"
            >
              {(["Phone", "Viber", "WalkIn", "VoIP"] as IntakeChannel[]).map((c) => (
                <button
                  type="button"
                  key={c}
                  aria-pressed={channel === c}
                  onClick={() => setChannel(c)}
                  className={`flex items-center justify-center py-2 rounded-md border text-xs font-semibold transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring ${
                    channel === c
                      ? "border-brand-primary bg-brand-primary text-white"
                      : "border-border-default bg-canvas text-text-primary hover:bg-surface-secondary"
                  }`}
                >
                  <span>{c === "WalkIn" ? "Walk-In" : c}</span>
                </button>
              ))}
            </div>
          </div>

          {/* Target Requester UUID */}
          <div>
            <label htmlFor="manual-requester-id" className="block text-xs font-semibold text-text-primary mb-1">
              Beneficiary Requester UUID (Optional)
            </label>
            <input
              id="manual-requester-id"
              type="text"
              placeholder="Leave blank to record under supervisor account..."
              value={requesterId}
              onChange={(e) => setRequesterId(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary font-mono focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          {/* Title */}
          <div>
            <label htmlFor="manual-ticket-title" className="block text-xs font-semibold text-text-primary mb-1">
              Problem Summary <span className="text-status-danger">*</span>
            </label>
            <input
              id="manual-ticket-title"
              type="text"
              required
              maxLength={200}
              placeholder="e.g. Workstation 4 continuous stationery jamming"
              value={title}
              onChange={(e) => setTitle(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          {/* Description */}
          <div>
            <label htmlFor="manual-ticket-desc" className="block text-xs font-semibold text-text-primary mb-1">
              Caller Narrative & Symptoms <span className="text-status-danger">*</span>
            </label>
            <textarea
              id="manual-ticket-desc"
              required
              rows={5}
              maxLength={10000}
              placeholder="Record the caller's verbatim statement and observed symptoms..."
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-sans"
            />
          </div>

          <div className="flex items-center justify-between pt-3 border-t border-border-default">
            <span className="text-3xs text-text-secondary">
              Mutating commands require Idempotency-Key and X-CSRF-TOKEN.
            </span>
            <Button type="submit" variant="primary" size="sm" isLoading={isSubmitting} className="gap-1.5 bg-brand-primary">
              <Send className="h-3.5 w-3.5" />
              <span>Persist Assisted Request</span>
            </Button>
          </div>
        </form>
      )}
    </div>
  );
};
