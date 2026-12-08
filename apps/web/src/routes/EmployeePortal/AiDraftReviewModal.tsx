import React from "react";
import { AlertTriangle, CheckCircle2, Info } from "lucide-react";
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

  return (
    <div className="rounded-md border border-border-default bg-surface-secondary/70 p-2.5 text-3xs text-text-secondary space-y-1">
      <div className="flex items-center gap-1.5 font-semibold text-text-primary">
        <Info className="h-3.5 w-3.5 text-brand-primary shrink-0" />
        <span>AI Provenance &amp; Review Disclosure</span>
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
            {provenance.qualification || "unqualified"}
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
  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title="Review Proposed AI Refinement"
      description="Review the structured draft proposal below. You must approve before it touches your form."
      maxWidth="xl"
    >
      <div className="space-y-3">
        <div className="rounded-md border border-brand-gold/40 bg-brand-gold-soft/60 p-3 text-xs text-[#5a4300] leading-relaxed">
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
              onChange={(e) => onChangeSuggestion(e.target.value)}
              className="w-full rounded-md border border-brand-gold bg-white p-2.5 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        <div className="flex items-center justify-end gap-2 pt-2 border-t border-border-default">
          <Button variant="ghost" size="sm" onClick={onClose}>
            Keep Original
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={onApply}
            className="gap-1.5 bg-brand-primary"
          >
            <CheckCircle2 className="h-3.5 w-3.5" />
            <span>Apply Refinement to Form</span>
          </Button>
        </div>
      </div>
    </Modal>
  );
};
