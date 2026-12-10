import React, { useEffect, useRef, useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import { ArrowLeft, Send, AlertCircle, AlertTriangle, CheckCircle2 } from "lucide-react";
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
  createAcceptedDraftOrigin,
  executeTicketAiRefinement,
  MAX_AI_SOURCE_TEXT_LENGTH,
  resolveAiCapabilityState,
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
import { Button, buttonVariants } from "../../components/ui/Button";
import { AiDraftReviewModal, PreSendAiBoundaryNotice, ProvenanceDisclosure } from "./AiDraftReviewModal";
import { TicketIntakeFields } from "./TicketIntakeFields";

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

  const handleAiRefine = async () => {
    setErrorMsg(null);
    setClarificationNotice(null);
    setIsAiLoading(true);

    try {
      const outcome = await executeTicketAiRefinement({
        description,
        language: aiLanguage,
        capability: aiCapability,
        hasPreSendConsent,
        requestDraft: async (payload) => {
          const response = await apiClient<DraftResponse>("/api/v1/ai/document-drafts", {
            method: "POST",
            body: JSON.stringify(payload),
            timeoutMs: 30000,
          });
          return response.data;
        },
        extractErrorDetails: (err) => {
          const apiErr = err instanceof ApiError ? err : null;
          return {
            status: apiErr?.status,
            code: apiErr?.code,
            fallbackMessage: formatApiError(
              err,
              "AI refinement endpoint unavailable. Manual editing preserved."
            ),
          };
        },
      });

      setHasPreSendConsent(outcome.nextPreSendConsent);

      if (outcome.kind === "blocked") {
        setConsentPromptHighlighted(outcome.highlightConsent);
        setErrorMsg(outcome.message);
        return;
      }

      setConsentPromptHighlighted(false);

      if (outcome.kind === "needs_clarification") {
        // Never surface suggestion text or overwrite manual text on clarification
        setClarificationNotice({
          warnings: outcome.warnings,
          provenance: outcome.provenance,
        });
        return;
      }

      if (outcome.kind === "suggestion") {
        setAiSourceSnapshot(outcome.sourceText);
        setEditableRefinedDesc(outcome.suggestion);
        setAiWarnings(outcome.warnings);
        setAiProvenance(outcome.provenance);
        setAiRequiresReview(outcome.requiresUserReview);
        setAiModalOpen(true);
        return;
      }

      if (outcome.kind === "error") {
        setConsentPromptHighlighted(outcome.highlightConsent);
      }
      setErrorMsg(outcome.message);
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

  const handleDescriptionChange = (nextVal: string) => {
    setDescription(nextVal);
    if (!nextVal.trim()) {
      setAcceptedDraftOrigin(null);
    }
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
      if (shouldRotateCommandKey(err)) pendingSubmitKeyRef.current = null;
      setErrorMsg(formatApiError(err, "Failed to communicate with the ticket creation endpoint."));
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
        <div role="alert" className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger">
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{errorMsg}</div>
        </div>
      )}

      <form onSubmit={handleSubmit} className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs">
        <TicketIntakeFields
          session={session}
          isSupervisor={isSupervisor}
          title={title}
          onTitleChange={setTitle}
          sourceChannel={sourceChannel}
          onSourceChannelChange={setSourceChannel}
          requesterId={requesterId}
          onRequesterIdChange={setRequesterId}
          description={description}
          onDescriptionChange={handleDescriptionChange}
          aiLanguage={aiLanguage}
          onAiLanguageChange={setAiLanguage}
          aiDisabled={aiDisabled}
          isAiLoading={isAiLoading}
          onAiRefine={handleAiRefine}
        />

        <div>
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
          <Link to="/" className={buttonVariants({ variant: "outline", size: "sm" })}>
            Cancel
          </Link>
          <Button type="submit" variant="primary" size="sm" isLoading={isSubmitting} className="gap-1.5 bg-brand-primary">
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
