import React, { useEffect, useState } from "react";
import { AlertTriangle, CheckCircle2, Info, ShieldAlert, Sparkles } from "lucide-react";
import {
  AiCapabilityState,
  formatProvenanceEditPolicy,
  isUnqualifiedProvenance,
  requiresPreSendConsent,
} from "../../lib/ai-draft";
import { AiDraftLanguage, DraftProvenance } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { Modal } from "../../components/ui/Modal";

export const LANGUAGE_LABELS: Record<AiDraftLanguage, string> = {
  en: "English",
  fil: "Filipino",
  taglish: "Taglish",
};

export const ProvenanceDisclosure: React.FC<{
  provenance: DraftProvenance | null;
  requiresUserReview?: boolean;
}> = ({ provenance, requiresUserReview = true }) => {
  if (!provenance && !requiresUserReview) return null;
  const isUnqualified = isUnqualifiedProvenance(provenance);
  const editPolicyBadge = formatProvenanceEditPolicy(provenance);

  return (
    <div className="rounded-md border border-border-default bg-surface-secondary/70 p-2.5 text-3xs text-text-secondary space-y-1.5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-1.5 font-semibold text-text-primary">
          <Info className="h-3.5 w-3.5 text-brand-primary shrink-0" />
          <span>AI Provenance &amp; Review Disclosure</span>
        </div>
        <div className="flex flex-wrap items-center gap-1.5">
          {editPolicyBadge && (
            <span
              data-testid="provenance-edit-policy"
              className="inline-flex items-center rounded-full border border-border-default bg-surface-pure px-2 py-0.5 text-[10px] font-medium text-text-secondary"
            >
              {editPolicyBadge}
            </span>
          )}
          {isUnqualified && (
            <span className="inline-flex items-center gap-1 rounded-full border border-tint-warning-border bg-tint-warning-bg px-2 py-0.5 text-[10px] font-bold uppercase tracking-wide text-tint-warning-text">
              <AlertTriangle className="h-3 w-3 shrink-0 text-status-warning" />
              <span>Unqualified</span>
            </span>
          )}
        </div>
      </div>
      {provenance ? (
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-4 gap-y-0.5">
          <div>
            <span className="font-semibold text-text-primary">Origin:</span>{" "}
            {provenance.external ? "External Provider" : "Local Provider"} ({provenance.provider})
          </div>
          <div>
            <span className="font-semibold text-text-primary">Model:</span>{" "}
            <span className="font-mono">
              {provenance.model}
              {provenance.modelVersion ? ` (${provenance.modelVersion})` : ""}
            </span>
          </div>
          <div>
            <span className="font-semibold text-text-primary">Qualification:</span>{" "}
            <span className={isUnqualified ? "font-semibold text-tint-warning-text" : undefined}>
              {provenance.qualification || "unqualified"}
            </span>
          </div>
          <div>
            <span className="font-semibold text-text-primary">Review Status:</span>{" "}
            {provenance.reviewStatus || (requiresUserReview ? "required" : "reviewed")}
          </div>
        </div>
      ) : (
        <div>
          <span className="font-semibold text-text-primary">Review Required:</span>{" "}
          Human verification is required before applying or submitting.
        </div>
      )}
      {isUnqualified && (
        <div
          role="status"
          data-testid="unqualified-model-warning"
          className="flex items-start gap-2 rounded-md border border-tint-warning-border bg-tint-warning-bg px-2.5 py-2 text-3xs font-medium text-tint-warning-text"
        >
          <AlertTriangle className="h-3.5 w-3.5 shrink-0 mt-0.5 text-status-warning" />
          <span>Experimental / Unqualified Model — verify facts manually before saving</span>
        </div>
      )}
    </div>
  );
};

interface PreSendAiBoundaryNoticeProps {
  capability: AiCapabilityState;
  isCapabilityChecking: boolean;
  hasConsent: boolean;
  onConsentChange: (checked: boolean) => void;
  consentPromptHighlighted: boolean;
  isAiLoading: boolean;
  canSendText: boolean;
  onSendForRefinement: () => void;
}

export const PreSendAiBoundaryNotice: React.FC<PreSendAiBoundaryNoticeProps> = ({
  capability,
  isCapabilityChecking,
  hasConsent,
  onConsentChange,
  consentPromptHighlighted,
  isAiLoading,
  canSendText,
  onSendForRefinement,
}) => {
  const aiDisabled = !capability.enabled;
  const consentRequired = requiresPreSendConsent(capability);
  const boundaryBadge = aiDisabled
    ? "AI Disabled"
    : isCapabilityChecking
      ? "Checking AI Boundary..."
      : !capability.externalBoundaryUnknown && capability.external === false
        ? capability.consentRequired
          ? "Local-Only (Consent Required)"
          : "Local-Only"
        : capability.external === true
          ? "External Staging Provider"
          : "External / Unverified Boundary";

  return (
    <div
      data-testid="ai-presend-boundary-notice"
      className={`rounded-xl border p-4 text-3xs space-y-2.5 transition-colors ${
        aiDisabled
          ? "border-border-default bg-surface-pure text-text-secondary"
          : consentPromptHighlighted && consentRequired && !hasConsent
            ? "border-tint-warning-border bg-tint-warning-bg text-tint-warning-text"
            : "border-border-default bg-surface-pure text-text-secondary"
      }`}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-1.5 font-semibold text-text-primary">
          <ShieldAlert className="h-3.5 w-3.5 text-brand-primary shrink-0" />
          <span>Pre-Send AI Processing Boundary Notice</span>
        </div>
        <div className="flex items-center gap-1.5">
          {!aiDisabled && !capability.qualified && (
            <span className="rounded-full border border-tint-warning-border bg-tint-warning-bg px-2 py-0.5 text-[10px] font-bold uppercase tracking-wide text-tint-warning-text">
              Unqualified
            </span>
          )}
          <span className="rounded-full border border-border-default bg-surface-secondary px-2 py-0.5 text-[10px] font-medium text-text-primary">
            {boundaryBadge}
          </span>
        </div>
      </div>

      {aiDisabled ? (
        <p className="leading-relaxed">
          AI documentation drafting is currently disabled or unconfigured on the server. Manual ticket description entry and submission remain fully available.
        </p>
      ) : (
        <>
          <p className="leading-relaxed">
            {consentRequired
              ? capability.external === true
                ? "Your ticket description text will be transmitted to an external staging AI drafting provider. Explicit pre-send consent is required. Avoid including sensitive credentials or confidential data. Original input is always preserved if declined, cancelled, or on service errors."
                : "Your ticket description text will be transmitted to the configured AI drafting service (server boundary is external or unverified). Explicit pre-send consent is required. Avoid including sensitive credentials or confidential data. Original input is always preserved if declined, cancelled, or on service errors."
              : "Server capability certifies local-only AI processing. Your description text stays on the configured local host. Human review is required before saving."}
          </p>

          {!capability.qualified && (
            <p
              data-testid="ai-unqualified-capability-notice"
              className="font-medium text-tint-warning-text"
            >
              Model qualification notice: current models are experimental/unqualified; verify all facts manually before saving, or submit your ticket manually without AI.
            </p>
          )}

          {consentRequired && (
            <div className="space-y-2 pt-1">
              <label
                htmlFor="ai-presend-consent"
                className="flex items-start gap-2 rounded-md border border-border-default bg-canvas p-2.5 text-xs text-text-primary cursor-pointer"
              >
                <input
                  id="ai-presend-consent"
                  type="checkbox"
                  checked={hasConsent}
                  onChange={(e) => onConsentChange(e.target.checked)}
                  className="mt-0.5 h-3.5 w-3.5 rounded border-border-default text-brand-primary focus:ring-2 focus:ring-focus-ring"
                />
                <span>
                  I consent to transmit my ticket description text to the configured AI drafting service (local or external staging provider) for refinement.
                </span>
              </label>
              <div className="flex justify-end">
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={onSendForRefinement}
                  disabled={!hasConsent || isAiLoading || !canSendText}
                  isLoading={isAiLoading}
                  className="gap-1.5 text-brand-primary border-brand-primary/40 hover:bg-brand-primary/5 h-7 text-3xs"
                >
                  <Sparkles className="h-3 w-3 text-brand-primary" />
                  <span>Send for AI Refinement</span>
                </Button>
              </div>
            </div>
          )}
        </>
      )}
    </div>
  );
};

interface AiDraftReviewModalProps {
  isOpen: boolean;
  onClose: () => void;
  language: AiDraftLanguage;
  originalText: string;
  editableSuggestion: string;
  onChangeSuggestion: (value: string) => void;
  warnings: string[];
  provenance: DraftProvenance | null;
  requiresUserReview: boolean;
  onApply: () => void;
}

export const AiDraftReviewModal: React.FC<AiDraftReviewModalProps> = ({
  isOpen,
  onClose,
  language,
  originalText,
  editableSuggestion,
  onChangeSuggestion,
  warnings,
  provenance,
  requiresUserReview,
  onApply,
}) => {
  const [hasReviewedFacts, setHasReviewedFacts] = useState(false);

  useEffect(() => {
    setHasReviewedFacts(false);
  }, [isOpen, originalText, provenance]);

  const handleSuggestionChange = (value: string) => {
    setHasReviewedFacts(false);
    onChangeSuggestion(value);
  };

  const applyDisabled =
    (requiresUserReview && !hasReviewedFacts) || !editableSuggestion.trim();

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title="Review Proposed AI Refinement"
      description="Review the structured draft proposal below. You must approve before it touches your form."
      maxWidth="xl"
    >
      <div className="space-y-3">
        <div className="rounded-md border border-brand-gold/40 bg-brand-gold-soft p-3 text-xs text-brand-gold-text leading-relaxed">
          <strong>Human Review Guardrail:</strong> AI cannot diagnose issues or invent unperformed tests. Verify all hardware facts and symptoms.
        </div>

        <ProvenanceDisclosure
          provenance={provenance}
          requiresUserReview={requiresUserReview}
        />

        {warnings.length > 0 && (
          <div className="rounded-md bg-status-warning/10 p-2.5 border border-status-warning/20 text-xs text-status-warning flex items-start gap-2">
            <AlertTriangle className="h-4 w-4 shrink-0 mt-0.5" />
            <div>{warnings.join(" ")}</div>
          </div>
        )}

        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          <div>
            <span className="block text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1">
              Original Input
            </span>
            <div className="rounded-md border border-border-default bg-canvas p-2.5 text-xs text-text-primary whitespace-pre-wrap max-h-48 overflow-y-auto">
              {originalText}
            </div>
          </div>

          <div>
            <label htmlFor="ai-draft-revision" className="block text-3xs font-bold uppercase tracking-wider text-brand-primary mb-1">
              Proposed Revision ({LANGUAGE_LABELS[language]})
            </label>
            <textarea
              id="ai-draft-revision"
              rows={6}
              value={editableSuggestion}
              onChange={(e) => handleSuggestionChange(e.target.value)}
              className="w-full rounded-md border border-brand-gold bg-canvas p-2.5 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        {requiresUserReview && (
          <label
            htmlFor="ai-draft-review-confirm"
            className="flex items-start gap-2 rounded-md border border-border-default bg-surface-secondary/60 p-2.5 text-xs text-text-primary cursor-pointer"
          >
            <input
              id="ai-draft-review-confirm"
              type="checkbox"
              checked={hasReviewedFacts}
              onChange={(e) => setHasReviewedFacts(e.target.checked)}
              className="mt-0.5 h-3.5 w-3.5 rounded border-border-default text-brand-primary focus:ring-2 focus:ring-focus-ring"
            />
            <span>
              I have compared the original input and proposed revision, and verified all hardware identifiers, quantities, dates, negations, and symptoms.
            </span>
          </label>
        )}

        <div className="flex items-center justify-end gap-2 pt-2 border-t border-border-default">
          <Button variant="ghost" size="sm" onClick={onClose}>
            Keep Original
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={onApply}
            disabled={applyDisabled}
            className="gap-1.5 bg-brand-primary"
          >
            <CheckCircle2 className="h-3.5 w-3.5" />
            <span>Apply Reviewed Draft</span>
          </Button>
        </div>
      </div>
    </Modal>
  );
};
