import { describe, it, expect } from "vitest";
import {
  buildDraftRequest,
  createAcceptedDraftOrigin,
  interpretDraftResponse,
  MAX_AI_SOURCE_TEXT_LENGTH,
  validateAiSourceText,
} from "../ai-draft";
import { CreateTicketRequest, DraftResponse } from "../types";

describe("AI document draft contract", () => {
  it("supports en, fil, and taglish languages and enforces 4000-char sourceText limit", () => {
    expect(buildDraftRequest("Printer jam", "en").language).toBe("en");
    expect(buildDraftRequest("Ayaw mag-print", "fil").language).toBe("fil");
    expect(buildDraftRequest("Nag-blink yung red light", "taglish").language).toBe("taglish");

    expect(validateAiSourceText("   ")).toMatch(/enter an issue description/i);
    expect(validateAiSourceText("a".repeat(MAX_AI_SOURCE_TEXT_LENGTH))).toBeNull();
    expect(validateAiSourceText("a".repeat(MAX_AI_SOURCE_TEXT_LENGTH + 1))).toMatch(
      /4000 characters or fewer/i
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
    }
  });

  it("produces DraftOriginInput with reviewAccepted: true upon human acceptance", () => {
    const response: DraftResponse = {
      status: "success",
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
      },
    };

    const interpreted = interpretDraftResponse(response);
    expect(interpreted.kind).toBe("suggestion");
    if (interpreted.kind === "suggestion") {
      expect(interpreted.provenance?.external).toBe(true);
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
