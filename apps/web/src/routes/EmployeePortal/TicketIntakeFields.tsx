import React from "react";
import { Sparkles } from "lucide-react";
import { MAX_AI_SOURCE_TEXT_LENGTH } from "../../lib/ai-draft";
import { AiDraftLanguage, TicketSource, UserSession } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { LANGUAGE_LABELS } from "./AiDraftReviewModal";

interface TicketIntakeFieldsProps {
  session: UserSession | null;
  isSupervisor: boolean;
  title: string;
  onTitleChange: (value: string) => void;
  sourceChannel: TicketSource;
  onSourceChannelChange: (value: TicketSource) => void;
  requesterId: string;
  onRequesterIdChange: (value: string) => void;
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
  isSupervisor,
  title,
  onTitleChange,
  sourceChannel,
  onSourceChannelChange,
  requesterId,
  onRequesterIdChange,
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
          onChange={(e) => onTitleChange(e.target.value)}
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
                onChange={(e) => onSourceChannelChange(e.target.value as TicketSource)}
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
                onChange={(e) => onRequesterIdChange(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-2 py-1 text-xs text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-mono"
              />
            </div>
          </div>
        </div>
      )}

      {/* Narrative Header & AI Refinement Toolbar */}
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
              onClick={onAiRefine}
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
          onChange={(e) => onDescriptionChange(e.target.value)}
          className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary leading-relaxed focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring font-sans"
        />
      </div>
    </>
  );
};
