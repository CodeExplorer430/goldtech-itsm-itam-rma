import React, { useEffect, useRef, useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import {
  Sparkles,
  ArrowLeft,
  Send,
  AlertCircle,
  AlertTriangle,
  CheckCircle2,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import {
  AiCapabilityResponse,
  AiCapabilityState,
  buildDraftRequest,
  createAcceptedDraftOrigin,
  formatAiDraftError,
  interpretDraftResponse,
  MAX_AI_SOURCE_TEXT_LENGTH,
  requiresPreSendConsent,
  resolveAiCapabilityState,
  validateAiSourceText,
} from "../../lib/ai-draft";
import {
  AiDraftLanguage,
  CreateTicketRequest,
  DraftOriginInput,
  DraftProvenance,
  DraftResponse,
  Ticket,
  TicketSource,
} from "../../lib/types";
import { Button } from "../../components/ui/Button";
import {
  AiDraftReviewModal,
  LANGUAGE_LABELS,
  PreSendAiBoundaryNotice,
  ProvenanceDisclosure,
} from "./AiDraftReviewModal";

export const TicketCreate: React.FC = () => {
  const navigate = useNavigate();
  const { session, isSupervisor } = useAuth();

  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [sourceChannel, setSourceChannel] = useState<TicketSource>("Web");
  const [requesterId, setRequesterId] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const pendingSubmitKeyRef = useRef<PendingCommandKeyState | null>(null);

  // AI Refinement State
  const [aiLanguage, setAiLanguage] = useState<AiDraftLanguage>("en");
  const [isAiLoading, setIsAiLoading] = useState(false);
  const [aiModalOpen, setAiModalOpen] = useState(false);
  const [aiSourceSnapshot, setAiSourceSnapshot] = useState("");
  const [editableRefinedDesc, setEditableRefinedDesc] = useState("");
  const [aiWarnings, setAiWarnings] = useState<string[]>([]);
  const [aiProvenance, setAiProvenance] = useState<DraftProvenance | null>(null);
  const [aiRequiresReview, setAiRequiresReview] = useState(true);
  const [clarificationNotice, setClarificationNotice] = useState<{
    warnings: string[];
    provenance: DraftProvenance | null;
  } | null>(null);
  const [acceptedDraftOrigin, setAcceptedDraftOrigin] = useState<DraftOriginInput | null>(null);
  const [aiCapability, setAiCapability] = useState<AiCapabilityState>(() =>
    resolveAiCapabilityState(null)
  );
  const [isCapabilityChecking, setIsCapabilityChecking] = useState(true);
  const [hasPreSendConsent, setHasPreSendConsent] = useState(false);
  const [consentPromptHighlighted, setConsentPromptHighlighted] = useState(false);

  useEffect(() => {
    let active = true;
    const controller = new AbortController();

    (async () => {
      try {
        const res = await apiClient<AiCapabilityResponse>("/api/v1/ai/capabilities", {
          method: "GET",
          timeoutMs: 4000,
          signal: controller.signal,
        });
        if (!active) return;
        setAiCapability(resolveAiCapabilityState(res.data));
      } catch {
        if (!active) return;
        // Fallback when /api/v1/ai/capabilities is absent/404 or unreachable: treat boundary as unknown.
        setAiCapability(resolveAiCapabilityState(null));
      } finally {
        if (active) setIsCapabilityChecking(false);
      }
    })();

    return () => {
      active = false;
      controller.abort();
    };
  }, []);

  const aiDisabled = !aiCapability.enabled;
  const consentRequired = requiresPreSendConsent(aiCapability);

  const handleAiRefine = async () => {
    if (aiDisabled) {
      setErrorMsg(
        "AI documentation assistant is disabled by server configuration. Your manual description remains usable."
      );
      return;
    }

    const validationError = validateAiSourceText(description);
    if (validationError) {
      setErrorMsg(validationError);
      return;
    }

    if (consentRequired && !hasPreSendConsent) {
      setConsentPromptHighlighted(true);
      setErrorMsg(
        "Pre-send consent required: confirm the Pre-Send AI Processing Boundary Notice opt-in checkbox before sending text for AI refinement."
      );
      return;
    }

    setConsentPromptHighlighted(false);
    setErrorMsg(null);
    setClarificationNotice(null);
    setIsAiLoading(true);

    try {
      const response = await apiClient<DraftResponse>("/api/v1/ai/document-drafts", {
        method: "POST",
        body: JSON.stringify(buildDraftRequest(description, aiLanguage)),
        timeoutMs: 30000,
      });

      const interpreted = interpretDraftResponse(response.data);
      if (interpreted.kind === "needs_clarification") {
        // Never surface suggestion text or overwrite manual text on clarification
        setClarificationNotice({
          warnings:
            interpreted.warnings.length > 0
              ? interpreted.warnings
              : [
                  "Additional factual details are required before an AI refinement can be proposed. Your manual description was kept unchanged.",
                ],
          provenance: interpreted.provenance,
        });
        return;
      }

      if (interpreted.kind === "suggestion") {
        setAiSourceSnapshot(interpreted.sourceText || description.trim());
        setEditableRefinedDesc(interpreted.suggestion);
        setAiWarnings(interpreted.warnings);
        setAiProvenance(interpreted.provenance);
        setAiRequiresReview(interpreted.requiresUserReview);
        setAiModalOpen(true);
        return;
      }

      setErrorMsg(
        "AI refinement returned no suggestion for the provided text. Please proceed with manual editing."
      );
    } catch (err) {
      const apiErr = err instanceof ApiError ? err : null;
      setErrorMsg(
        formatAiDraftError(
          apiErr?.status,
          apiErr?.code,
          formatApiError(err, "AI refinement endpoint unavailable. Manual editing preserved.")
        )
      );
    } finally {
      setIsAiLoading(false);
    }
  };

  const handleCloseAiModal = () => {
    setAiModalOpen(false);
    setHasPreSendConsent(false);
  };

  const handleApplyAiRefinement = () => {
    if (editableRefinedDesc.trim()) {
      setDescription(editableRefinedDesc.trim());
      setAcceptedDraftOrigin(createAcceptedDraftOrigin(aiSourceSnapshot || description.trim()));
      setClarificationNotice(null);
    }
    setAiModalOpen(false);
    setHasPreSendConsent(false);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);

    if (!title.trim() || !description.trim()) {
      setErrorMsg("Title and description are required.");
      return;
    }

    if (title.length > 200) {
      setErrorMsg("Title must be 200 characters or fewer.");
      return;
    }

    const payload: CreateTicketRequest = {
      title: title.trim(),
      description: description.trim(),
      sourceChannel,
      ...(isSupervisor && requesterId.trim() ? { requesterId: requesterId.trim() } : {}),
      ...(acceptedDraftOrigin ? { draftOrigin: acceptedDraftOrigin } : {}),
    };

    const fingerprint = buildCommandFingerprint("/api/v1/tickets", null, payload);
    const keyState = resolvePendingCommandKey(pendingSubmitKeyRef.current, fingerprint);
    pendingSubmitKeyRef.current = keyState;

    setIsSubmitting(true);
    try {
      const res = await apiClient<Ticket>("/api/v1/tickets", {
        method: "POST",
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingSubmitKeyRef.current = null;
      navigate(`/tickets/${res.data.id}`);
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingSubmitKeyRef.current = null;
      }
      setErrorMsg(
        formatApiError(err, "Failed to communicate with the ticket creation endpoint.")
      );
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="max-w-2xl mx-auto space-y-4">
      <div className="flex items-center gap-3">
        <Link to="/" aria-label="Back to Ticket Queue" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Submit Support Ticket</h1>
          <p className="text-xs text-text-secondary">
            Creates an authoritative, immutable audit-tracked record in the service database.
          </p>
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

      <form
        onSubmit={handleSubmit}
        className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs"
      >
        {/* Requester Identity Context */}
        <div className="rounded-lg bg-surface-secondary p-3 border border-border-default flex flex-wrap items-center justify-between gap-2 text-xs text-text-secondary">
          <div>
            <span className="font-semibold text-text-primary">Authenticated User:</span>{" "}
            {session?.username || session?.id.slice(0, 8)}
          </div>
          <div>
            <span className="font-semibold text-text-primary">Role Scope:</span>{" "}
            {session?.roles?.join(", ") || "Requester"}
          </div>
        </div>

        {/* Title */}
        <div>
          <div className="flex justify-between items-center mb-1">
            <label htmlFor="ticket-title-input" className="block text-xs font-semibold text-text-primary">
              Issue Summary <span className="text-status-danger">*</span>
            </label>
            <span className="text-3xs text-text-secondary font-mono tabular-nums">
              {title.length}/200
            </span>
          </div>
          <input
            id="ticket-title-input"
            type="text"
            required
            maxLength={200}
            placeholder="e.g. Barcode scanner unpowered at packing station 3"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/60 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
        </div>

        {/* Supervisor Options for Manual Intake */}
        {isSupervisor && (
          <div className="rounded-lg border border-border-default bg-canvas p-3 space-y-3">
            <span className="block text-3xs font-bold uppercase tracking-wider text-text-secondary">
              Supervisor Manual Intake Delegation
            </span>
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label
                  htmlFor="ticket-source-channel"
                  className="block text-3xs font-semibold text-text-primary mb-1"
                >
                  Intake Channel
                </label>
                <select
                  id="ticket-source-channel"
                  value={sourceChannel}
                  onChange={(e) => setSourceChannel(e.target.value as TicketSource)}
                  className="w-full rounded-md border border-border-default bg-white px-2 py-1 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                >
                  <option value="Web">Web (Self-Service)</option>
                  <option value="Phone">Phone Call</option>
                  <option value="Viber">Viber Message</option>
                  <option value="WalkIn">Walk-In Intake</option>
                  <option value="VoIP">VoIP Telephony</option>
                </select>
              </div>

              <div>
                <label
                  htmlFor="ticket-requester-id"
                  className="block text-3xs font-semibold text-text-primary mb-1"
                >
                  Requester UUID (Optional)
                </label>
                <input
                  id="ticket-requester-id"
                  type="text"
                  placeholder="Leave blank for self"
                  value={requesterId}
                  onChange={(e) => setRequesterId(e.target.value)}
                  className="w-full rounded-md border border-border-default bg-white px-2 py-1 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-mono"
                />
              </div>
            </div>
          </div>
        )}

        {/* Description & AI Refinement */}
        <div>
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 mb-1">
            <div className="flex items-center gap-2">
              <label htmlFor="ticket-desc-input" className="block text-xs font-semibold text-text-primary">
                Detailed Narrative <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {description.length}/10000
              </span>
              {description.trim().length > MAX_AI_SOURCE_TEXT_LENGTH && (
                <span className="text-3xs text-status-warning font-medium">
                  (Exceeds {MAX_AI_SOURCE_TEXT_LENGTH}-char AI draft limit)
                </span>
              )}
            </div>

            {/* AI Refinement Toolbar */}
            <div className="flex flex-wrap items-center gap-1.5">
              <span className="text-3xs text-text-secondary">Language:</span>
              <div className="inline-flex rounded border border-border-default p-0.5 bg-surface-secondary">
                {(["en", "fil", "taglish"] as AiDraftLanguage[]).map((lang) => (
                  <button
                    key={lang}
                    type="button"
                    aria-pressed={aiLanguage === lang}
                    disabled={aiDisabled}
                    onClick={() => setAiLanguage(lang)}
                    className={`px-1.5 py-0.5 text-3xs font-medium rounded transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed ${
                      aiLanguage === lang
                        ? "bg-white text-brand-primary shadow-2xs"
                        : "text-text-secondary hover:text-text-primary"
                    }`}
                  >
                    {LANGUAGE_LABELS[lang]}
                  </button>
                ))}
              </div>

              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={handleAiRefine}
                disabled={aiDisabled}
                isLoading={isAiLoading}
                className="gap-1 text-brand-primary border-brand-primary/30 hover:bg-brand-primary/5 h-6 text-3xs"
              >
                <Sparkles className="h-3 w-3 text-brand-primary" />
                <span>Refine Description</span>
              </Button>
            </div>
          </div>

          <textarea
            id="ticket-desc-input"
            required
            rows={6}
            maxLength={10000}
            placeholder="Provide observed fault symptoms, location, and hardware identifiers verbatim..."
            value={description}
            onChange={(e) => {
              const nextVal = e.target.value;
              setDescription(nextVal);
              if (!nextVal.trim()) {
                setAcceptedDraftOrigin(null);
              }
            }}
            className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary leading-relaxed focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-sans"
          />

          <PreSendAiBoundaryNotice
            capability={aiCapability}
            isCapabilityChecking={isCapabilityChecking}
            hasConsent={hasPreSendConsent}
            onConsentChange={(checked) => {
              setHasPreSendConsent(checked);
              if (checked) {
                setConsentPromptHighlighted(false);
              }
            }}
            consentPromptHighlighted={consentPromptHighlighted}
            isAiLoading={isAiLoading}
            canSendText={Boolean(description.trim())}
            onSendForRefinement={handleAiRefine}
          />

          {clarificationNotice && (
            <div className="mt-2 space-y-2 rounded-lg border border-status-warning/30 bg-status-warning/10 p-3 text-xs text-text-primary">
              <div className="flex items-start gap-2 text-status-warning">
                <AlertTriangle className="h-4 w-4 shrink-0 mt-0.5" />
                <div className="space-y-1">
                  <p className="font-semibold">Clarification Needed Before AI Drafting</p>
                  <ul className="list-disc pl-4 space-y-0.5 text-text-primary">
                    {clarificationNotice.warnings.map((warning, idx) => (
                      <li key={idx}>{warning}</li>
                    ))}
                  </ul>
                </div>
              </div>
              <ProvenanceDisclosure
                provenance={clarificationNotice.provenance}
                requiresUserReview={true}
              />
            </div>
          )}

          {acceptedDraftOrigin && (
            <div className="mt-2 rounded-md border border-status-success/30 bg-status-success/10 px-3 py-2 text-3xs text-status-success flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5">
                <CheckCircle2 className="h-3.5 w-3.5 shrink-0" />
                <span>
                  Human-reviewed AI draft applied. Draft provenance will be recorded with your submission.
                </span>
              </div>
              <button
                type="button"
                onClick={() => setAcceptedDraftOrigin(null)}
                className="underline font-medium hover:opacity-80 cursor-pointer"
              >
                Clear Origin
              </button>
            </div>
          )}

          <p className="mt-1 text-3xs text-text-secondary">
            AI refinement is human-reviewed assistance (max {MAX_AI_SOURCE_TEXT_LENGTH} characters). It will never overwrite text or submit without your explicit confirmation.
          </p>
        </div>

        {/* Action Controls */}
        <div className="flex items-center justify-end gap-2 pt-3 border-t border-border-default">
          <Link to="/">
            <Button type="button" variant="outline" size="sm">
              Cancel
            </Button>
          </Link>
          <Button
            type="submit"
            variant="primary"
            size="sm"
            isLoading={isSubmitting}
            className="gap-1.5 bg-brand-primary"
          >
            <Send className="h-3.5 w-3.5" />
            <span>Submit Request</span>
          </Button>
        </div>
      </form>

      <AiDraftReviewModal
        isOpen={aiModalOpen}
        onClose={handleCloseAiModal}
        language={aiLanguage}
        originalText={aiSourceSnapshot || description}
        editableSuggestion={editableRefinedDesc}
        onChangeSuggestion={setEditableRefinedDesc}
        warnings={aiWarnings}
        provenance={aiProvenance}
        requiresUserReview={aiRequiresReview}
        onApply={handleApplyAiRefinement}
      />
    </div>
  );
};
