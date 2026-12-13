import { describe, it, expect, vi } from "vitest";
import {
  buildDraftRequest,
  createAcceptedDraftOrigin,
  executeTicketAiRefinement,
  formatAiDraftError,
  formatProvenanceEditPolicy,
  interpretDraftResponse,
  isUnqualifiedProvenance,
  MAX_AI_SOURCE_TEXT_LENGTH,
  requiresPreSendConsent,
  resolveAiCapabilityState,
  validateAiSourceText,
} from "../ai-draft";
import { CreateTicketRequest, DraftResponse } from "../types";

describe("AI document draft contract", () => {
  it("supports en, fil, and taglish languages, explicit externalProcessingConsent, and 4000-char limit", () => {
    expect(buildDraftRequest("Printer jam", "en")).toEqual({
      task: "refine_ticket",
      sourceText: "Printer jam",
      language: "en",
      recordKind: "ticket",
      externalProcessingConsent: false,
    });
    expect(buildDraftRequest("Ayaw mag-print", "fil", true)).toEqual({
      task: "refine_ticket",
      sourceText: "Ayaw mag-print",
      language: "fil",
      recordKind: "ticket",
      externalProcessingConsent: true,
    });
    expect(buildDraftRequest("Nag-blink yung red light", "taglish", false).language).toBe("taglish");

    expect(validateAiSourceText("   ")).toMatch(/enter an issue description/i);
    expect(validateAiSourceText("a".repeat(MAX_AI_SOURCE_TEXT_LENGTH))).toBeNull();
    expect(validateAiSourceText("a".repeat(MAX_AI_SOURCE_TEXT_LENGTH + 1))).toMatch(
      /4000 characters or fewer/i
    );

    const unknownCap = resolveAiCapabilityState(null);
    expect(unknownCap.enabled).toBe(true);
    expect(unknownCap.externalBoundaryUnknown).toBe(true);
    expect(unknownCap.consentRequired).toBe(true);
    expect(unknownCap.qualified).toBe(false);
    expect(requiresPreSendConsent(unknownCap)).toBe(true);

    const externalCap = resolveAiCapabilityState({
      enabled: true,
      external: true,
      qualified: false,
      consentRequired: true,
    });
    expect(externalCap.externalBoundaryUnknown).toBe(false);
    expect(externalCap.qualified).toBe(false);
    expect(externalCap.consentRequired).toBe(true);
    expect(requiresPreSendConsent(externalCap)).toBe(true);

    const localCap = resolveAiCapabilityState({
      enabled: true,
      external: false,
      qualified: false,
      consentRequired: false,
    });
    expect(localCap.externalBoundaryUnknown).toBe(false);
    expect(localCap.consentRequired).toBe(false);
    expect(requiresPreSendConsent(localCap)).toBe(false);

    const localWithConsentCap = resolveAiCapabilityState({
      enabled: true,
      external: false,
      qualified: false,
      consentRequired: true,
    });
    expect(requiresPreSendConsent(localWithConsentCap)).toBe(true);

    const disabledCap = resolveAiCapabilityState({
      enabled: false,
      external: false,
      qualified: false,
      consentRequired: false,
    });
    expect(disabledCap.enabled).toBe(false);

    expect(formatAiDraftError(403, "ai_consent_required", "fallback")).toMatch(
      /consent is required/i
    );
    expect(formatAiDraftError(403, "ai_context_required", "fallback")).toMatch(
      /context is required/i
    );
    expect(formatAiDraftError(403, "forbidden", "fallback")).toMatch(/not authorized/i);
    expect(formatAiDraftError(429, "ai_busy", "fallback")).toMatch(/busy/i);
    expect(formatAiDraftError(503, "ai_disabled", "fallback")).toMatch(/disabled/i);
    expect(formatAiDraftError(503, "ai_circuit_open", "fallback")).toMatch(/temporarily paused/i);
    expect(formatAiDraftError(503, "ai_unavailable", "fallback")).toMatch(/unavailable/i);
    expect(formatAiDraftError(504, "ai_timeout", "fallback")).toMatch(/timed out/i);
    expect(formatAiDraftError(502, "ai_invalid_output", "fallback")).toMatch(/invalid response/i);
    expect(formatAiDraftError(undefined, undefined, "fallback")).toBe("fallback");
  });

  it("resets hasPreSendConsent after every completed refinement request (suggested, needs_clarification, empty, error)", async () => {
    const externalCapability = resolveAiCapabilityState({
      enabled: true,
      external: true,
      qualified: false,
      consentRequired: true,
    });

    const blockedRequest = vi.fn();
    const blocked = await executeTicketAiRefinement({
      description: "Scanner failed at bay 2",
      language: "en",
      capability: externalCapability,
      hasPreSendConsent: false,
      requestDraft: blockedRequest,
    });
    expect(blocked.kind).toBe("blocked");
    expect(blocked.nextPreSendConsent).toBe(false);
    expect(blockedRequest).not.toHaveBeenCalled();

    const successRequest = vi.fn().mockResolvedValue({
      status: "suggested",
      suggestion: "Scanner failed at bay 2.",
      warnings: [],
      requiresUserReview: true,
      sourceText: "Scanner failed at bay 2",
      sourceVersion: null,
    } satisfies DraftResponse);
    const successOutcome = await executeTicketAiRefinement({
      description: "Scanner failed at bay 2",
      language: "en",
      capability: externalCapability,
      hasPreSendConsent: true,
      requestDraft: successRequest,
    });
    expect(successOutcome.kind).toBe("suggestion");
    expect(successOutcome.nextPreSendConsent).toBe(false);
    expect(successRequest).toHaveBeenCalledWith(
      expect.objectContaining({ externalProcessingConsent: true })
    );

    const clarificationOutcome = await executeTicketAiRefinement({
      description: "broken",
      language: "en",
      capability: externalCapability,
      hasPreSendConsent: true,
      requestDraft: vi.fn().mockResolvedValue({
        status: "needs_clarification",
        suggestion: null,
        warnings: ["remove_sensitive_input"],
        requiresUserReview: true,
        sourceText: "broken",
        sourceVersion: null,
      } satisfies DraftResponse),
    });
    expect(clarificationOutcome.kind).toBe("needs_clarification");
    expect(clarificationOutcome.nextPreSendConsent).toBe(false);

    const emptyOutcome = await executeTicketAiRefinement({
      description: "broken",
      language: "en",
      capability: externalCapability,
      hasPreSendConsent: true,
      requestDraft: vi.fn().mockResolvedValue({
        status: "suggested",
        suggestion: null,
        warnings: [],
        requiresUserReview: true,
        sourceText: "broken",
        sourceVersion: null,
      } satisfies DraftResponse),
    });
    expect(emptyOutcome.kind).toBe("empty");
    expect(emptyOutcome.nextPreSendConsent).toBe(false);

    const consentErrorOutcome = await executeTicketAiRefinement({
      description: "broken",
      language: "en",
      capability: externalCapability,
      hasPreSendConsent: true,
      requestDraft: vi.fn().mockRejectedValue({ status: 403, code: "ai_consent_required" }),
    });
    expect(consentErrorOutcome.kind).toBe("error");
    expect(consentErrorOutcome.nextPreSendConsent).toBe(false);
    if (consentErrorOutcome.kind === "error") {
      expect(consentErrorOutcome.highlightConsent).toBe(true);
      expect(consentErrorOutcome.message).toMatch(/consent is required/i);
    }

    const localCapability = resolveAiCapabilityState({
      enabled: true,
      external: false,
      qualified: false,
      consentRequired: false,
    });
    const localRequest = vi.fn().mockResolvedValue({
      status: "suggested",
      suggestion: "Printer offline.",
      warnings: [],
      requiresUserReview: true,
      sourceText: "Printer offline",
      sourceVersion: null,
    } satisfies DraftResponse);
    const localOutcome = await executeTicketAiRefinement({
      description: "Printer offline",
      language: "en",
      capability: localCapability,
      hasPreSendConsent: false,
      requestDraft: localRequest,
    });
    expect(localOutcome.kind).toBe("suggestion");
    expect(localOutcome.nextPreSendConsent).toBe(false);
    expect(localRequest).toHaveBeenCalledWith(
      expect.objectContaining({ externalProcessingConsent: false })
    );
  });

  it("never exposes suggestion text when status is needs_clarification", () => {
    const response: DraftResponse = {
      status: "needs_clarification",
      suggestion: "Should never be rendered",
      warnings: ["Specify device serial or location."],
      requiresUserReview: true,
      sourceText: "broken printer",
      sourceVersion: null,
      provenance: {
        provider: "ollama",
        external: false,
        model: "qwen2.5:7b",
        modelVersion: "v1",
        generatedAt: "2026-12-08T06:00:00Z",
        durationMs: 120,
        qualification: "unqualified",
        reviewStatus: "required",
      },
    };

    const result = interpretDraftResponse(response);
    expect(result.kind).toBe("needs_clarification");
    expect("suggestion" in result).toBe(false);
    if (result.kind === "needs_clarification") {
      expect(result.warnings).toEqual(["Specify device serial or location."]);
      expect(result.provenance?.external).toBe(false);
      expect(result.provenance?.model).toBe("qwen2.5:7b");
      expect(result.provenance?.qualification).toBe("unqualified");
      expect(isUnqualifiedProvenance(result.provenance)).toBe(true);
    }
  });

  it("produces DraftOriginInput with reviewAccepted: true upon human acceptance", () => {
    const response: DraftResponse = {
      status: "suggested",
      suggestion: "Packing station 3 barcode scanner is unresponsive when powered.",
      warnings: ["Verify station number."],
      requiresUserReview: true,
      sourceText: "scanner dead at station 3",
      sourceVersion: null,
      provenance: {
        provider: "openai",
        external: true,
        model: "gpt-4o-mini",
        modelVersion: null,
        generatedAt: "2026-12-08T06:00:00Z",
        durationMs: 240,
        qualification: "unqualified",
        reviewStatus: "required",
        editPolicy: "human_review_required",
      },
    };

    const interpreted = interpretDraftResponse(response);
    expect(interpreted.kind).toBe("suggestion");
    if (interpreted.kind === "suggestion") {
      expect(interpreted.provenance?.external).toBe(true);
      expect(interpreted.provenance?.qualification).toBe("unqualified");
      expect(interpreted.provenance?.editPolicy).toBe("human_review_required");
      expect(formatProvenanceEditPolicy(interpreted.provenance)).toBe(
        "Policy: human_review_required"
      );
      expect(
        formatProvenanceEditPolicy({ ...response.provenance!, editPolicy: null })
      ).toBeNull();
      expect(
        formatProvenanceEditPolicy({ ...response.provenance!, editPolicy: undefined })
      ).toBeNull();
      expect(formatProvenanceEditPolicy(null)).toBeNull();
      expect(isUnqualifiedProvenance(interpreted.provenance)).toBe(true);
      expect(
        isUnqualifiedProvenance({
          ...response.provenance!,
          qualification: "qualified",
        })
      ).toBe(false);
      expect(isUnqualifiedProvenance(null)).toBe(false);
      const origin = createAcceptedDraftOrigin(interpreted.sourceText);
      expect(origin).toEqual({
        sourceText: "scanner dead at station 3",
        reviewAccepted: true,
      });

      const ticketPayload: CreateTicketRequest = {
        title: "Barcode scanner unpowered",
        description: interpreted.suggestion,
        sourceChannel: "Web",
        draftOrigin: origin,
      };
      expect(ticketPayload.draftOrigin?.reviewAccepted).toBe(true);
    }
  });
});
