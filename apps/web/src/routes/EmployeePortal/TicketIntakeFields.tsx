import React from "react";
import { Link } from "react-router-dom";
import { PhoneCall, Sparkles } from "lucide-react";
import { MAX_AI_SOURCE_TEXT_LENGTH } from "../../lib/ai-draft";
import { AiDraftLanguage, UserSession } from "../../lib/types";
import { Button, buttonVariants } from "../../components/ui/Button";
import { LANGUAGE_LABELS } from "./AiDraftReviewModal";

interface TicketIntakeFieldsProps {
  session: UserSession | null;
  canManualIntake: boolean;
  title: string;
  onTitleChange: (value: string) => void;
  description: string;
  onDescriptionChange: (value: string) => void;
  aiLanguage: AiDraftLanguage;
  onAiLanguageChange: (value: AiDraftLanguage) => void;
  aiDisabled: boolean;
  isAiLoading: boolean;
  onAiRefine: () => void;
}

export const TicketIntakeFields: React.FC<TicketIntakeFieldsProps> = ({
  session,
  canManualIntake,
  title,
  onTitleChange,
  description,
  onDescriptionChange,
  aiLanguage,
  onAiLanguageChange,
  aiDisabled,
  isAiLoading,
  onAiRefine,
}) => {
  return (
    <>
      {/* Requester Identity Context */}
      <div className="rounded-lg bg-surface-secondary p-3 border border-border-default flex flex-wrap items-center justify-between gap-2 text-xs text-text-secondary">
        <div>
          <span className="font-semibold text-text-primary">Signed in as:</span>{" "}
          {session?.username || session?.id.slice(0, 8)}
        </div>
        <div>
          <span className="font-semibold text-text-primary">Role:</span>{" "}
          {session?.roles?.join(", ") || "Requester"}
        </div>
      </div>

      {/* Staff shortcut to fast phone / walk-in intake */}
      {canManualIntake && (
        <div className="rounded-lg border border-brand-primary/25 bg-brand-primary/5 p-3 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 text-xs">
          <div className="flex items-center gap-2 text-text-primary">
            <PhoneCall className="h-4 w-4 text-brand-primary shrink-0" aria-hidden="true" />
            <span>Recording a phone, VoIP, Viber, or walk-in request for another employee?</span>
          </div>
          <Link
            to="/manual-intake"
            className={buttonVariants({
              variant: "outline",
              size: "sm",
              className: "shrink-0 bg-white",
            })}
          >
            Record phone / walk-in request
          </Link>
        </div>
      )}

      {/* Problem Summary */}
      <div>
        <div className="flex justify-between items-center mb-1">
          <label htmlFor="ticket-title-input" className="block text-xs font-semibold text-text-primary">
            Problem summary <span className="text-status-danger">*</span>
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
          placeholder="e.g. Barcode scanner has no power at packing station 3"
          value={title}
          onChange={(e) => onTitleChange(e.target.value)}
          className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/60 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
        />
      </div>

      {/* Description & Optional AI Wording Helper */}
      <div>
        <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 mb-1">
          <div className="flex items-center gap-2">
            <label htmlFor="ticket-desc-input" className="block text-xs font-semibold text-text-primary">
              What happened <span className="text-status-danger">*</span>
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

          <div className="flex flex-wrap items-center gap-1.5">
            <span className="text-3xs text-text-secondary">Language:</span>
            <div className="inline-flex rounded border border-border-default p-0.5 bg-surface-secondary">
              {(["en", "fil", "taglish"] as AiDraftLanguage[]).map((lang) => (
                <button
                  key={lang}
                  type="button"
                  aria-pressed={aiLanguage === lang}
                  disabled={aiDisabled}
                  onClick={() => onAiLanguageChange(lang)}
                  className={`px-1.5 py-0.5 text-3xs font-medium rounded transition-colors cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed focus:outline-none focus:ring-2 focus:ring-focus-ring ${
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
              onClick={onAiRefine}
              disabled={aiDisabled}
              isLoading={isAiLoading}
              className="gap-1 text-brand-primary border-brand-primary/30 hover:bg-brand-primary/5 h-6 text-3xs"
            >
              <Sparkles className="h-3 w-3 text-brand-primary" aria-hidden="true" />
              <span>Refine Description</span>
            </Button>
          </div>
        </div>

        <textarea
          id="ticket-desc-input"
          required
          rows={6}
          maxLength={10000}
          placeholder="Describe what is not working, where you are located, and any error message..."
          value={description}
          onChange={(e) => onDescriptionChange(e.target.value)}
          className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary leading-relaxed focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-sans"
        />
      </div>
    </>
  );
};
