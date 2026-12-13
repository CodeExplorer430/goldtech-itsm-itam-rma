import {
  AiDraftLanguage,
  DraftCapability,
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
  language: AiDraftLanguage,
  externalProcessingConsent = false
): DraftRequest {
  return {
    task: "refine_ticket",
    sourceText: sourceText.trim(),
    language,
    recordKind: "ticket",
    externalProcessingConsent: externalProcessingConsent === true,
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

  if (response.status === "unavailable") {
    return {
      kind: "empty",
      warnings,
      provenance,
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

export type AiCapabilityResponse = DraftCapability;

export interface AiCapabilityState {
  enabled: boolean;
  external: boolean | null;
  externalBoundaryUnknown: boolean;
  qualified: boolean;
  consentRequired: boolean;
}

/**
 * Resolves AI service capability safely. When the backend capability endpoint
 * is absent (404) or omits boundary metadata, falls back fail-closed with
 * externalBoundaryUnknown = true and consentRequired = true.
 */
export function resolveAiCapabilityState(
  raw?: AiCapabilityResponse | null
): AiCapabilityState {
  if (!raw) {
    return {
      enabled: true,
      external: null,
      externalBoundaryUnknown: true,
      qualified: false,
      consentRequired: true,
    };
  }

  const hasKnownBoundary = typeof raw.external === "boolean";
  const external = hasKnownBoundary ? (raw.external as boolean) : null;
  const consentRequired =
    typeof raw.consentRequired === "boolean"
      ? raw.consentRequired
      : external !== false;

  return {
    enabled: raw.enabled !== false,
    external,
    externalBoundaryUnknown: !hasKnownBoundary,
    qualified: raw.qualified === true,
    consentRequired,
  };
}

/**
 * Never transmit text without explicit opt-in consent unless backend
 * capability explicitly certifies local-only processing (external === false
 * and consentRequired === false).
 */
export function requiresPreSendConsent(capability: AiCapabilityState): boolean {
  return (
    capability.consentRequired ||
    capability.external !== false ||
    capability.externalBoundaryUnknown
  );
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

/**
 * Formats server-supplied DraftProvenance.editPolicy as an informational badge label
 * without fabricating a fallback when absent or blank.
 */
export function formatProvenanceEditPolicy(
  provenance: DraftProvenance | null | undefined
): string | null {
  const editPolicy = provenance?.editPolicy?.trim();
  return editPolicy ? `Policy: ${editPolicy}` : null;
}

export function formatAiDraftError(
  status: number | undefined,
  code: string | undefined,
  fallbackFormatted: string
): string {
  if (status === 403) {
    if (code === "ai_consent_required") {
      return "External AI processing consent is required before sending text to an external provider. Your manual description was preserved.";
    }
    if (code === "ai_context_required") {
      return "Ticket context is required for this AI operation. Your manual description was preserved.";
    }
    return "You are not authorized to use AI refinement for this request. Your manual description was preserved.";
  }
  if (status === 429 || code === "ai_busy") {
    return "AI drafting service is currently busy handling another request. Please retry shortly; your manual description was preserved.";
  }
  if (status === 502) {
    return "AI drafting service returned an invalid response. Your manual description was preserved.";
  }
  if (status === 503) {
    if (code === "ai_disabled") {
      return "AI documentation assistant is disabled on the server. Your manual description was preserved.";
    }
    if (code === "ai_circuit_open") {
      return "AI documentation assistant is temporarily paused after repeated provider errors. Your manual description was preserved.";
    }
    return "AI documentation assistant is unavailable or unconfigured on the server. Your manual description was preserved.";
  }
  if (status === 504) {
    return "AI refinement request timed out. Your manual description was preserved.";
  }
  return fallbackFormatted;
}

export type TicketAiRefinementOutcome =
  | {
      kind: "blocked";
      reason: "disabled" | "invalid_input" | "consent_required";
      message: string;
      highlightConsent: boolean;
      nextPreSendConsent: boolean;
    }
  | {
      kind: "needs_clarification";
      warnings: string[];
      provenance: DraftProvenance | null;
      nextPreSendConsent: false;
    }
  | {
      kind: "suggestion";
      sourceText: string;
      suggestion: string;
      warnings: string[];
      provenance: DraftProvenance | null;
      requiresUserReview: boolean;
      nextPreSendConsent: false;
    }
  | {
      kind: "empty";
      message: string;
      nextPreSendConsent: false;
    }
  | {
      kind: "error";
      message: string;
      highlightConsent: boolean;
      nextPreSendConsent: false;
    };

export async function executeTicketAiRefinement(params: {
  description: string;
  language: AiDraftLanguage;
  capability: AiCapabilityState;
  hasPreSendConsent: boolean;
  requestDraft: (payload: DraftRequest) => Promise<DraftResponse>;
  extractErrorDetails?: (err: unknown) => {
    status?: number;
    code?: string;
    fallbackMessage: string;
  };
}): Promise<TicketAiRefinementOutcome> {
  const {
    description,
    language,
    capability,
    hasPreSendConsent,
    requestDraft,
    extractErrorDetails,
  } = params;

  if (!capability.enabled) {
    return {
      kind: "blocked",
      reason: "disabled",
      message:
        "AI documentation assistant is disabled by server configuration. Your manual description remains usable.",
      highlightConsent: false,
      nextPreSendConsent: hasPreSendConsent,
    };
  }

  const validationError = validateAiSourceText(description);
  if (validationError) {
    return {
      kind: "blocked",
      reason: "invalid_input",
      message: validationError,
      highlightConsent: false,
      nextPreSendConsent: hasPreSendConsent,
    };
  }

  const consentRequired = requiresPreSendConsent(capability);
  if (consentRequired && !hasPreSendConsent) {
    return {
      kind: "blocked",
      reason: "consent_required",
      message:
        "Pre-send consent required: confirm the Pre-Send AI Processing Boundary Notice opt-in checkbox before sending text for AI refinement.",
      highlightConsent: true,
      nextPreSendConsent: false,
    };
  }

  const consentForRequest = consentRequired && hasPreSendConsent;
  try {
    const response = await requestDraft(
      buildDraftRequest(description, language, consentForRequest)
    );
    const interpreted = interpretDraftResponse(response);

    if (interpreted.kind === "needs_clarification") {
      return {
        kind: "needs_clarification",
        warnings:
          interpreted.warnings.length > 0
            ? interpreted.warnings
            : [
                "Additional factual details are required before an AI refinement can be proposed. Your manual description was kept unchanged.",
              ],
        provenance: interpreted.provenance,
        nextPreSendConsent: false,
      };
    }

    if (interpreted.kind === "suggestion") {
      return {
        kind: "suggestion",
        sourceText: interpreted.sourceText || description.trim(),
        suggestion: interpreted.suggestion,
        warnings: interpreted.warnings,
        provenance: interpreted.provenance,
        requiresUserReview: interpreted.requiresUserReview,
        nextPreSendConsent: false,
      };
    }

    return {
      kind: "empty",
      message:
        "AI refinement returned no suggestion for the provided text. Please proceed with manual editing.",
      nextPreSendConsent: false,
    };
  } catch (err) {
    const details = extractErrorDetails
      ? extractErrorDetails(err)
      : {
          status:
            typeof err === "object" && err !== null && "status" in err
              ? Number((err as { status?: unknown }).status)
              : undefined,
          code:
            typeof err === "object" && err !== null && "code" in err
              ? String((err as { code?: unknown }).code)
              : undefined,
          fallbackMessage:
            "AI refinement endpoint unavailable. Manual editing preserved.",
        };
    return {
      kind: "error",
      message: formatAiDraftError(
        details.status,
        details.code,
        details.fallbackMessage
      ),
      highlightConsent: details.code === "ai_consent_required",
      nextPreSendConsent: false,
    };
  }
}
