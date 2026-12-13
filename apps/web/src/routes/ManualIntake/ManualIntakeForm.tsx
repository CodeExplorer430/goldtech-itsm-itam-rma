import React, { useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  PhoneCall,
  ShieldAlert,
  CheckCircle,
  Send,
  AlertCircle,
  ChevronDown,
  ChevronUp,
  Info,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  apiClient,
  buildCommandFingerprint,
  formatApiError,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { CHANNEL_LABELS, formatDirectoryEntryLabel } from "../../lib/directory";
import { CreateTicketRequest, DirectoryEntry, IntakeChannel, Ticket } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { UserDirectoryPicker } from "../../components/common/UserDirectoryPicker";

const MANUAL_CHANNELS: IntakeChannel[] = ["Phone", "VoIP", "Viber", "WalkIn"];

export interface ManualIntakeFormProps {
  initialShowOptionalDetails?: boolean;
}

export const ManualIntakeForm: React.FC<ManualIntakeFormProps> = ({
  initialShowOptionalDetails = false,
}) => {
  const navigate = useNavigate();
  const { session, isSupervisor, isTechnician } = useAuth();
  const canIntake = isSupervisor || isTechnician;

  const [channel, setChannel] = useState<IntakeChannel>("Phone");
  const [requesterId, setRequesterId] = useState("");
  const [selectedRequester, setSelectedRequester] = useState<DirectoryEntry | null>(null);
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [showOptionalDetails, setShowOptionalDetails] = useState(initialShowOptionalDetails);
  const [equipmentReference, setEquipmentReference] = useState("");
  const [location, setLocation] = useState("");
  const [department, setDepartment] = useState("");

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [submittedTicket, setSubmittedTicket] = useState<Ticket | null>(null);
  const [submittedRequesterLabel, setSubmittedRequesterLabel] = useState<string>("");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const pendingKeyRef = useRef<PendingCommandKeyState | null>(null);
  const isSubmittingRef = useRef(false);

  if (!canIntake) {
    return (
      <div className="max-w-xl py-12">
        <div className="rounded-xl border border-status-warning/30 bg-status-warning/5 p-6 text-center space-y-3">
          <ShieldAlert className="mx-auto h-8 w-8 text-status-warning" />
          <h2 className="text-sm font-bold text-text-primary">Staff Access Required</h2>
          <p className="text-xs text-text-secondary leading-relaxed">
            Recording phone, VoIP, Viber, or walk-in support requests is limited to technicians and supervisors.
          </p>
          <div className="pt-2">
            <Button variant="outline" size="sm" onClick={() => navigate("/")}>
              Back to Support Requests
            </Button>
          </div>
        </div>
      </div>
    );
  }

  const resetForm = () => {
    setSubmittedTicket(null);
    setSubmittedRequesterLabel("");
    setTitle("");
    setDescription("");
    setRequesterId("");
    setSelectedRequester(null);
    setEquipmentReference("");
    setLocation("");
    setDepartment("");
    setShowOptionalDetails(false);
    setErrorMsg(null);
    pendingKeyRef.current = null;
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmittingRef.current) return;
    setErrorMsg(null);

    const trimmedTitle = title.trim();
    const trimmedDesc = description.trim();
    if (!trimmedTitle || !trimmedDesc) {
      setErrorMsg("Problem summary and what was reported are required.");
      return;
    }

    const payload: CreateTicketRequest = {
      title: trimmedTitle,
      description: trimmedDesc,
      sourceChannel: channel,
      ...(requesterId.trim() ? { requesterId: requesterId.trim() } : {}),
      ...(equipmentReference.trim() ? { equipmentReference: equipmentReference.trim() } : {}),
      ...(location.trim() ? { location: location.trim() } : {}),
      ...(department.trim() ? { department: department.trim() } : {}),
    };

    const fingerprint = buildCommandFingerprint("/api/v1/tickets", null, payload);
    const nextKeyState = resolvePendingCommandKey(pendingKeyRef.current, fingerprint);
    pendingKeyRef.current = nextKeyState;

    isSubmittingRef.current = true;
    setIsSubmitting(true);
    try {
      const res = await apiClient<Ticket>("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify(payload),
        idempotencyKey: nextKeyState.key,
      });

      const requesterSummary = selectedRequester
        ? formatDirectoryEntryLabel(selectedRequester)
        : session?.username
          ? `${session.username} (signed-in staff)`
          : "Signed-in staff account";

      setSubmittedRequesterLabel(requesterSummary);
      setSubmittedTicket(res.data);
      pendingKeyRef.current = null;
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingKeyRef.current = null;
      }
      setErrorMsg(formatApiError(err, "Could not save the support request. Please try again."));
    } finally {
      isSubmittingRef.current = false;
      setIsSubmitting(false);
    }
  };

  return (
    <div className="w-full space-y-5">
      <div>
        <div className="flex items-center gap-2">
          <PhoneCall className="h-5 w-5 text-brand-primary" aria-hidden="true" />
          <h1 className="text-lg font-bold text-text-primary">Record Phone or Walk-In Request</h1>
        </div>
        <p className="text-xs text-text-secondary mt-0.5">
          Log an employee support request received by phone, VoIP, Viber, or walk-in.
        </p>
      </div>

      {errorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{errorMsg}</div>
        </div>
      )}

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <div className="lg:col-span-8">
      {submittedTicket ? (
        <div className="rounded-xl border border-status-success/30 bg-status-success/5 p-6 space-y-4">
          <div className="text-center space-y-1.5">
            <CheckCircle className="mx-auto h-8 w-8 text-status-success" aria-hidden="true" />
            <h2 className="text-base font-bold text-text-primary">Support request recorded</h2>
            <p className="text-xs text-text-secondary">{submittedTicket.title}</p>
          </div>

          <dl className="grid grid-cols-1 sm:grid-cols-3 gap-3 rounded-lg border border-border-default bg-surface-pure p-3.5 text-xs">
            <div>
              <dt className="text-3xs font-semibold uppercase text-text-secondary">Reference</dt>
              <dd className="font-mono font-semibold text-brand-primary mt-0.5 break-all">
                {submittedTicket.id}
              </dd>
            </div>
            <div>
              <dt className="text-3xs font-semibold uppercase text-text-secondary">Channel</dt>
              <dd className="font-medium text-text-primary mt-0.5">
                {CHANNEL_LABELS[submittedTicket.sourceChannel] ?? submittedTicket.sourceChannel}
              </dd>
            </div>
            <div>
              <dt className="text-3xs font-semibold uppercase text-text-secondary">Requester</dt>
              <dd className="font-medium text-text-primary mt-0.5 truncate">
                {submittedRequesterLabel || submittedTicket.reportedBy}
              </dd>
            </div>
          </dl>

          <div className="flex flex-wrap justify-center gap-2 pt-1">
            <Button variant="secondary" size="sm" onClick={resetForm}>
              Record another request
            </Button>
            <Button
              variant="primary"
              size="sm"
              onClick={() => navigate(`/tickets/${submittedTicket.id}`)}
            >
              Open support request
            </Button>
          </div>
        </div>
      ) : (
        <form
          onSubmit={handleSubmit}
          className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-5 sm:p-6"
        >
          {/* Channel Selector */}
          <div>
            <span
              id="manual-intake-channel-label"
              className="block text-xs font-semibold text-text-primary mb-1.5"
            >
              How the request arrived <span className="text-status-danger">*</span>
            </span>
            <div
              role="group"
              aria-labelledby="manual-intake-channel-label"
              className="grid grid-cols-2 sm:grid-cols-4 gap-2"
            >
              {MANUAL_CHANNELS.map((c) => (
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
                  <span>{CHANNEL_LABELS[c]}</span>
                </button>
              ))}
            </div>
          </div>

          {/* Searchable Requester Picker */}
          <UserDirectoryPicker
            id="manual-requester-id"
            kind="requesters"
            label="Requesting employee (optional)"
            value={requesterId}
            selectedEntry={selectedRequester}
            onChange={(nextId, entry) => {
              setRequesterId(nextId);
              setSelectedRequester(entry);
            }}
            helperText="Leave blank to record under your signed-in staff account."
          />

          {/* Problem Summary */}
          <div>
            <div className="flex items-center justify-between mb-1">
              <label
                htmlFor="manual-ticket-title"
                className="block text-xs font-semibold text-text-primary"
              >
                Problem summary <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {title.length}/200
              </span>
            </div>
            <input
              id="manual-ticket-title"
              type="text"
              required
              maxLength={200}
              placeholder="e.g. Workstation 4 printer keeps jamming"
              value={title}
              onChange={(e) => setTitle(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          {/* What Was Reported */}
          <div>
            <label
              htmlFor="manual-ticket-desc"
              className="block text-xs font-semibold text-text-primary mb-1"
            >
              What was reported <span className="text-status-danger">*</span>
            </label>
            <textarea
              id="manual-ticket-desc"
              required
              rows={4}
              maxLength={10000}
              placeholder="Write what the employee reported and any error message seen..."
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas p-3 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-sans"
            />
          </div>

          {/* Collapsible Optional Details */}
          <div className="rounded-lg border border-border-default bg-canvas">
            <button
              type="button"
              aria-expanded={showOptionalDetails}
              aria-controls="manual-optional-details"
              onClick={() => setShowOptionalDetails((prev) => !prev)}
              className="flex w-full items-center justify-between px-3.5 py-2.5 text-xs font-semibold text-text-primary hover:bg-surface-secondary/60 rounded-lg cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              <span>Optional details (equipment, location, department)</span>
              {showOptionalDetails ? (
                <ChevronUp className="h-4 w-4 text-text-secondary" aria-hidden="true" />
              ) : (
                <ChevronDown className="h-4 w-4 text-text-secondary" aria-hidden="true" />
              )}
            </button>

            {showOptionalDetails && (
              <div
                id="manual-optional-details"
                className="grid grid-cols-1 sm:grid-cols-3 gap-3 border-t border-border-default p-3.5"
              >
                <div>
                  <label
                    htmlFor="manual-equipment-ref"
                    className="block text-3xs font-semibold text-text-primary mb-1"
                  >
                    Equipment / Service Tag
                  </label>
                  <input
                    id="manual-equipment-ref"
                    type="text"
                    maxLength={120}
                    placeholder="e.g. GT-IT-0012"
                    value={equipmentReference}
                    onChange={(e) => setEquipmentReference(e.target.value)}
                    className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                </div>

                <div>
                  <label
                    htmlFor="manual-location"
                    className="block text-3xs font-semibold text-text-primary mb-1"
                  >
                    Location
                  </label>
                  <input
                    id="manual-location"
                    type="text"
                    maxLength={120}
                    placeholder="e.g. Packing Bay 2"
                    value={location}
                    onChange={(e) => setLocation(e.target.value)}
                    className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                </div>

                <div>
                  <label
                    htmlFor="manual-department"
                    className="block text-3xs font-semibold text-text-primary mb-1"
                  >
                    Department
                  </label>
                  <input
                    id="manual-department"
                    type="text"
                    maxLength={120}
                    placeholder="e.g. Warehouse"
                    value={department}
                    onChange={(e) => setDepartment(e.target.value)}
                    className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                </div>
              </div>
            )}
          </div>

          <div className="flex flex-wrap items-center justify-end gap-2 pt-3 border-t border-border-default">
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => navigate("/")}
            >
              Cancel
            </Button>
            <Button
              type="submit"
              variant="primary"
              size="sm"
              isLoading={isSubmitting}
              className="gap-1.5 bg-brand-primary"
            >
              <Send className="h-3.5 w-3.5" aria-hidden="true" />
              <span>Record support request</span>
            </Button>
          </div>
        </form>
      )}
        </div>

        <aside className="lg:col-span-4 space-y-4">
          {!submittedTicket && (
            <div
              role="note"
              className="flex items-start gap-2 rounded-xl border border-brand-primary/20 bg-surface-secondary p-4 text-xs text-text-secondary leading-relaxed"
            >
              <Info className="h-4 w-4 shrink-0 text-brand-primary mt-0.5" aria-hidden="true" />
              <span>
                Check existing requests before recording a duplicate; retries are protected automatically.
              </span>
            </div>
          )}

          <div className="rounded-xl border border-border-default bg-surface-pure p-4 space-y-2.5 text-xs">
            <h2 className="text-xs font-bold text-text-primary">Intake Context</h2>
            <dl className="space-y-1.5 text-text-secondary">
              <div className="flex items-center justify-between gap-2">
                <dt className="font-medium">Recorded by</dt>
                <dd className="font-semibold text-text-primary truncate">
                  {session?.username || session?.id.slice(0, 8)}
                </dd>
              </div>
              <div className="flex items-center justify-between gap-2">
                <dt className="font-medium">Selected channel</dt>
                <dd className="font-medium text-text-primary truncate">
                  {CHANNEL_LABELS[channel]}
                </dd>
              </div>
            </dl>
          </div>
        </aside>
      </div>
    </div>
  );
};
