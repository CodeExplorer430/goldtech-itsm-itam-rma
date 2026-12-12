import React, { useEffect, useRef, useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import { ArrowLeft, Send, AlertCircle, AlertTriangle, CheckCircle2, PhoneCall } from "lucide-react";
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
} from "../../lib/types";
import { Button, buttonVariants } from "../../components/ui/Button";
import { AiDraftReviewModal, PreSendAiBoundaryNotice, ProvenanceDisclosure } from "./AiDraftReviewModal";
import { TicketIntakeFields } from "./TicketIntakeFields";

export const TicketCreate: React.FC = () => {
  const navigate = useNavigate();
  const { session, isSupervisor, isTechnician } = useAuth();
  const canManualIntake = isSupervisor || isTechnician;

  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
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
      sourceChannel: "Web",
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
      setErrorMsg(formatApiError(err, "Could not submit your support request. Please check your connection and try again."));
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="w-full space-y-5">
      <div className="flex items-center gap-3">
        <Link
          to="/"
          aria-label="Back to Support Requests"
          className="text-text-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
        >
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">New Support Request</h1>
          <p className="text-xs text-text-secondary">
            Tell IT support what went wrong so a technician can help.
          </p>
        </div>
      </div>

      {errorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-tint-danger-border bg-tint-danger-bg p-3 text-xs text-tint-danger-text"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5 text-status-danger" />
          <div>{errorMsg}</div>
        </div>
      )}

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <form
          onSubmit={handleSubmit}
          className="lg:col-span-8 xl:col-span-8 space-y-4 rounded-xl border border-border-default bg-surface-pure p-5 sm:p-6"
        >
          <TicketIntakeFields
            title={title}
            onTitleChange={setTitle}
            description={description}
            onDescriptionChange={handleDescriptionChange}
            aiLanguage={aiLanguage}
            onAiLanguageChange={setAiLanguage}
            aiDisabled={aiDisabled}
            isAiLoading={isAiLoading}
            onAiRefine={handleAiRefine}
          />

          {clarificationNotice && (
            <div className="space-y-2 rounded-lg border border-tint-warning-border bg-tint-warning-bg p-3 text-xs text-tint-warning-text">
              <div className="flex items-start gap-2">
                <AlertTriangle className="h-4 w-4 shrink-0 mt-0.5 text-status-warning" />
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
            <div className="rounded-md border border-tint-success-border bg-tint-success-bg px-3 py-2 text-3xs text-tint-success-text flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5">
                <CheckCircle2 className="h-3.5 w-3.5 shrink-0 text-status-success" />
                <span>
                  Human-reviewed AI draft applied. Draft provenance will be recorded with your submission.
                </span>
              </div>
              <button
                type="button"
                onClick={() => setAcceptedDraftOrigin(null)}
                className="underline font-medium hover:opacity-80 cursor-pointer shrink-0"
              >
                Clear Origin
              </button>
            </div>
          )}

          {/* Action Controls */}
          <div className="flex flex-wrap items-center justify-end gap-2 pt-3 border-t border-border-default">
            <Link to="/" className={buttonVariants({ variant: "outline", size: "sm" })}>
              Cancel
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

        {/* Right Context & AI Boundary Column */}
        <aside className="lg:col-span-4 xl:col-span-4 space-y-4">
          <div className="rounded-xl border border-border-default bg-surface-pure p-4 space-y-2.5 text-xs">
            <h2 className="text-xs font-bold text-text-primary">Requester Context</h2>
            <dl className="space-y-1.5 text-text-secondary">
              <div className="flex items-center justify-between gap-2">
                <dt className="font-medium">Signed in as</dt>
                <dd className="font-semibold text-text-primary truncate">
                  {session?.username || session?.id.slice(0, 8)}
                </dd>
              </div>
              <div className="flex items-center justify-between gap-2">
                <dt className="font-medium">Role</dt>
                <dd className="font-medium text-text-primary truncate">
                  {session?.roles?.join(", ") || "Requester"}
                </dd>
              </div>
            </dl>

            {canManualIntake && (
              <div className="pt-2.5 border-t border-border-default space-y-2">
                <div className="flex items-start gap-2 text-text-secondary">
                  <PhoneCall className="h-3.5 w-3.5 text-brand-primary shrink-0 mt-0.5" aria-hidden="true" />
                  <span>Recording a phone, VoIP, Viber, or walk-in request for another employee?</span>
                </div>
                <Link
                  to="/manual-intake"
                  className={buttonVariants({
                    variant: "outline",
                    size: "sm",
                    className: "w-full justify-center",
                  })}
                >
                  Record phone / walk-in request
                </Link>
              </div>
            )}
          </div>

          <div className="space-y-2">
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

            <p className="px-1 text-3xs text-text-secondary leading-relaxed">
              AI refinement is human-reviewed assistance (max {MAX_AI_SOURCE_TEXT_LENGTH} characters). It will never overwrite text or submit without your explicit confirmation.
            </p>
          </div>
        </aside>
      </div>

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
