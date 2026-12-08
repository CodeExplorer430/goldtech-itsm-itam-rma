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

export interface AiCapabilityResponse {
  enabled?: boolean;
  external?: boolean | null;
  provider?: string | null;
  qualified?: boolean | null;
}

export interface AiCapabilityState {
  enabled: boolean;
  external: boolean | null;
  externalBoundaryUnknown: boolean;
  provider: string | null;
  qualified: boolean;
}

/**
 * Resolves AI service capability safely. When the backend capability endpoint
 * is absent (404) or omits boundary metadata, falls back fail-closed with
 * externalBoundaryUnknown = true so pre-send consent is required.
 */
export function resolveAiCapabilityState(
  raw?: AiCapabilityResponse | null
): AiCapabilityState {
  if (!raw) {
    return {
      enabled: true,
      external: null,
      externalBoundaryUnknown: true,
      provider: null,
      qualified: false,
    };
  }

  const hasKnownBoundary = typeof raw.external === "boolean";
  return {
    enabled: raw.enabled !== false,
    external: hasKnownBoundary ? (raw.external as boolean) : null,
    externalBoundaryUnknown: !hasKnownBoundary,
    provider:
      typeof raw.provider === "string" && raw.provider.trim()
        ? raw.provider.trim()
        : null,
    qualified: raw.qualified === true,
  };
}

/**
 * Never transmit text without explicit opt-in consent unless backend
 * capability explicitly certifies local-only processing (external === false).
 */
export function requiresPreSendConsent(capability: AiCapabilityState): boolean {
  return capability.external !== false || capability.externalBoundaryUnknown;
}

/**
 * Returns true when provenance is present and indicates an unqualified (or
 * unspecified qualification) model whose facts must be verified manually.
 */
export function isUnqualifiedProvenance(
  provenance: DraftProvenance | null | undefined
): boolean {
  if (!provenance) return false;
  const qualification = (provenance.qualification ?? "unqualified").trim().toLowerCase();
  return qualification === "unqualified";
}

export function formatAiDraftError(
  status: number | undefined,
  code: string | undefined,
  fallbackFormatted: string
): string {
  if (status === 503) {
    return code === "ai_disabled"
      ? "AI documentation assistant is disabled on the server. Your manual description was preserved."
      : "AI documentation assistant is unavailable or unconfigured on the server. Your manual description was preserved.";
  }
  if (status === 504) {
    return "AI refinement request timed out. Your manual description was preserved.";
  }
  if (status === 502) {
    return "AI drafting service returned an invalid response. Your manual description was preserved.";
  }
  if (status === 403) {
    return "You are not authorized to use AI refinement for this request. Your manual description was preserved.";
  }
  return fallbackFormatted;
}
