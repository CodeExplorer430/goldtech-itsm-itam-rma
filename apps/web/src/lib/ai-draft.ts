import {
  AiDraftLanguage,
  DraftOriginInput,
  DraftProvenance,
  DraftRequest,
  DraftResponse,
} from "./types";

export const MAX_AI_SOURCE_TEXT_LENGTH = 4000;

export function validateAiSourceText(sourceText: string): string | null {
  const trimmed = sourceText.trim();
  if (!trimmed) {
    return "Please enter an issue description first before requesting AI refinement.";
  }
  if (trimmed.length > MAX_AI_SOURCE_TEXT_LENGTH) {
    return `AI draft source text must be ${MAX_AI_SOURCE_TEXT_LENGTH} characters or fewer (currently ${trimmed.length}).`;
  }
  return null;
}

export function buildDraftRequest(
  sourceText: string,
  language: AiDraftLanguage
): DraftRequest {
  return {
    task: "refine_ticket",
    sourceText: sourceText.trim(),
    language,
    recordKind: "ticket",
  };
}

export type InterpretedDraft =
  | {
      kind: "needs_clarification";
      warnings: string[];
      provenance: DraftProvenance | null;
      sourceText: string;
    }
  | {
      kind: "suggestion";
      suggestion: string;
      warnings: string[];
      requiresUserReview: boolean;
      provenance: DraftProvenance | null;
      sourceText: string;
    }
  | {
      kind: "empty";
      warnings: string[];
      provenance: DraftProvenance | null;
    };

/**
 * Interprets DraftResponse safely: when status is "needs_clarification",
 * suggestion text is never exposed so manual user input remains untouched.
 */
export function interpretDraftResponse(response: DraftResponse): InterpretedDraft {
  const warnings = Array.isArray(response.warnings) ? response.warnings : [];
  const provenance = response.provenance ?? null;

  if (response.status === "needs_clarification") {
    return {
      kind: "needs_clarification",
      warnings,
      provenance,
      sourceText: response.sourceText,
    };
  }

  const suggestion = response.suggestion?.trim();
  if (suggestion) {
    return {
      kind: "suggestion",
      suggestion,
      warnings,
      requiresUserReview: response.requiresUserReview !== false,
      provenance,
      sourceText: response.sourceText,
    };
  }

  return {
    kind: "empty",
    warnings,
    provenance,
  };
}

export function createAcceptedDraftOrigin(sourceText: string): DraftOriginInput {
  return {
    sourceText,
    reviewAccepted: true,
  };
}
