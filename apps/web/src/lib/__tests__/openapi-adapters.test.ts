import { describe, it, expect, vi, afterEach } from "vitest";
import { ApiError, apiClient, isValidQrToken } from "../api-client";
import {
  canPerformTechnicianActions,
  canReadTicketTechnical,
  formatClaimCommandError,
  formatTicketCommandError,
  formatTicketFindings,
  formatTicketLoadError,
  getTicketEventDisplay,
  getVisibleTechnicalSummary,
  isValidDiagnosisPayload,
} from "../../routes/EmployeePortal/TicketDetail";
import {
  formatUnassignedQueueError,
  isClaimStaleItemError,
} from "../../routes/EmployeePortal/ticketVisibility";
import {
  buildDirectorySearchUrl,
  CAUSE_STATUS_LABELS,
  fetchDirectoryEntries,
  formatCauseStatusLabel,
  formatDirectoryEntryLabel,
  formatDirectoryError,
  formatOutcomeStatusLabel,
  isExplicitDiagnosisVerification,
  LEGACY_UNKNOWN_STATUS,
  LEGACY_UNRECORDED_LABEL,
  OUTCOME_STATUS_LABELS,
  PENDING_REASON_LABELS,
} from "../directory";
import {
  AssetPage,
  AssetTechnicalReport,
  AssetView,
  CaseDto,
  CasePage,
  CreateTicketRequest,
  Diagnosis,
  DirectoryEntry,
  IntakeRequest,
  RegisterAsset,
  ServiceCommand,
  ServiceReport,
  Ticket,
  UnassignedTicketPage,
} from "../types";

describe("OpenAPI Asset & RMA adapter contracts", () => {
  it("validates 64-hex qrToken strictly and rejects synthetic prefixes", () => {
    const valid64Hex = "a".repeat(64);
    expect(isValidQrToken(valid64Hex)).toBe(true);
    expect(isValidQrToken("0123456789abcdef".repeat(4))).toBe(true);

    expect(isValidQrToken("gtq_v1_00000000-0000-0000-0000-000000000001")).toBe(false);
    expect(isValidQrToken("a".repeat(63))).toBe(false);
    expect(isValidQrToken("g".repeat(64))).toBe(false);
    expect(isValidQrToken(null)).toBe(false);
    expect(isValidQrToken(undefined)).toBe(false);
  });

  it("matches AssetView, AssetPage, RegisterAsset, and AssetTechnicalReport OpenAPI shapes", () => {
    const reg: RegisterAsset = {
      description: "Dell Latitude 5440",
      specifications: "Core i5, 16GB RAM",
      condition: "Good",
      location: "Main HQ",
    };
    expect(reg.description).toBe("Dell Latitude 5440");

    const asset: AssetView = {
      id: "11111111-1111-1111-1111-111111111111",
      serviceTag: "GT-IT-0001",
      description: reg.description,
      specifications: reg.specifications,
      condition: reg.condition,
      location: reg.location,
      custodianId: null,
      technicianId: null,
      version: 1,
      createdAt: "2026-12-08T00:00:00Z",
      qrToken: "f".repeat(64),
    };

    const page: AssetPage = {
      items: [asset],
      nextCursor: null,
    };
    expect(page.items[0].serviceTag).toBe("GT-IT-0001");

    const report: AssetTechnicalReport = {
      asset: {
        id: asset.id,
        serviceTag: asset.serviceTag,
        description: asset.description,
        specifications: asset.specifications,
        condition: asset.condition,
        location: asset.location,
        custodianId: null,
        technicianId: null,
      },
      sourceAssetVersion: 1,
      generatedAt: "2026-12-08T00:00:00Z",
      coverage: {
        mode: "bounded",
        limit: 25,
        componentAfter: null,
        inspectionAfter: null,
        changeAfter: null,
      },
      currentComponents: { items: [], nextCursor: null },
      inspections: { items: [], nextCursor: null },
      componentChanges: { items: [], nextCursor: null },
      physicalFields: {
        technicianSignature: "",
        requesterSignature: "",
        approval: "",
      },
    };
    expect(report.physicalFields.technicianSignature).toBe("");
  });

  it("matches IntakeRequest, CaseDto, CasePage, ServiceCommand, and ServiceReport OpenAPI shapes", () => {
    const intake: IntakeRequest = {
      customerReference: "Octagon Ref #102",
      model: "Asus PG279QM",
      serialNumber: "SN-9920141",
      reportedIssue: "No backlight",
      intakeCondition: "Box and adapter included",
    };

    const caseDto: CaseDto = {
      case: {
        id: "22222222-2222-2222-2222-222222222222",
        number: 1,
        productId: "33333333-3333-3333-3333-333333333333",
        intakeBy: "44444444-4444-4444-4444-444444444444",
        receivedAt: "2026-12-08T00:00:00Z",
        technicianId: null,
        status: "Assessed",
        reportedIssue: intake.reportedIssue,
        intakeCondition: intake.intakeCondition,
        findings: "Faulty LED driver",
        disposition: "Replace board",
        evidence: "Bench voltage log #4",
        version: 3,
      },
      product: {
        customerReference: intake.customerReference,
        model: intake.model,
        serialNumber: intake.serialNumber,
      },
      rma: {
        reference: "GT-RMA-000001",
      },
    };

    const page: CasePage = { items: [caseDto], nextCursor: 1 };
    expect(page.items[0].rma.reference).toBe("GT-RMA-000001");

    const releaseCmd: ServiceCommand = {
      recipientReference: "Maria Santos",
      externalApprovalReference: "AUTH-2026-10",
    };
    expect(releaseCmd.externalApprovalReference).toBe("AUTH-2026-10");

    const report: ServiceReport = {
      record: caseDto,
      physicalSignature: "",
      approvalSignature: "",
      isDraft: false,
    };
    expect(report.isDraft).toBe(false);
  });

  it("enforces TicketDetail technical visibility and requester privacy helpers across roles", () => {
    const requesterSession = { id: "66666666-6666-6666-6666-666666666666", roles: ["Requester"] };
    const assignedTechSession = { id: "77777777-7777-7777-7777-777777777777", roles: ["Technician"] };
    const unassignedTechSession = { id: "99999999-9999-9999-9999-999999999999", roles: ["Technician"] };
    const supervisorSession = { id: "88888888-8888-8888-8888-888888888888", roles: ["Supervisor"] };

    const assignedTicket = {
      technicianId: assignedTechSession.id,
      findings: ["  PSU rail unstable  ", "Replaced cable"],
      verifiedDiagnosisId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
    };
    const unassignedTicket = {
      technicianId: null,
      findings: "Internal notes",
      verifiedDiagnosisId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
    };

    expect(canReadTicketTechnical(requesterSession, assignedTicket)).toBe(false);
    expect(canReadTicketTechnical(unassignedTechSession, assignedTicket)).toBe(false);
    expect(canReadTicketTechnical(unassignedTechSession, unassignedTicket)).toBe(false);
    expect(canReadTicketTechnical(assignedTechSession, assignedTicket)).toBe(true);
    expect(canReadTicketTechnical(supervisorSession, assignedTicket)).toBe(true);
    expect(canReadTicketTechnical(supervisorSession, unassignedTicket)).toBe(true);
    expect(canReadTicketTechnical(null, assignedTicket)).toBe(false);

    expect(canPerformTechnicianActions(requesterSession, assignedTicket)).toBe(false);
    expect(canPerformTechnicianActions(unassignedTechSession, assignedTicket)).toBe(false);
    expect(canPerformTechnicianActions(unassignedTechSession, unassignedTicket)).toBe(false);
    expect(canPerformTechnicianActions(supervisorSession, assignedTicket)).toBe(false);
    expect(canPerformTechnicianActions(assignedTechSession, assignedTicket)).toBe(true);

    const sampleDiagnosis: Diagnosis = {
      id: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      ticketId: "55555555-5555-5555-5555-555555555555",
      workCycle: 1,
      verifiedBy: assignedTechSession.id,
      text: "Faulty power supply rail",
      evidence: "Multimeter 3.1V on 5V rail",
      causeStatus: "ConfirmedCause",
      outcomeStatus: "VerifiedResolved",
      at: "2026-12-08T02:00:00Z",
    };

    expect(formatTicketFindings(assignedTicket.findings)).toBe("PSU rail unstable\nReplaced cable");
    expect(formatTicketFindings("  Single finding  ")).toBe("Single finding");
    expect(formatTicketFindings(null)).toBe("");

    expect(getVisibleTechnicalSummary(assignedTicket, sampleDiagnosis, false)).toEqual({
      visible: false,
      findingsText: "",
      diagnosis: null,
    });
    expect(getVisibleTechnicalSummary(assignedTicket, sampleDiagnosis, true)).toEqual({
      visible: true,
      findingsText: "PSU rail unstable\nReplaced cable",
      diagnosis: sampleDiagnosis,
    });

    expect(getTicketEventDisplay({ text: null }, false)).toEqual({
      isPlaceholder: true,
      displayText: "Technical text withheld per requester privacy policy",
    });
    expect(getTicketEventDisplay({ text: null }, true)).toEqual({
      isPlaceholder: true,
      displayText: "No event details recorded.",
    });
    expect(getTicketEventDisplay({ text: "   " }, true)).toEqual({
      isPlaceholder: true,
      displayText: "No event details recorded.",
    });
    expect(getTicketEventDisplay({ text: "Printer offline" }, false)).toEqual({
      isPlaceholder: false,
      displayText: "Printer offline",
    });
  });

  it("matches practical workflow directory, unassigned queue, pending, and diagnosis outcome contracts", async () => {
    const entryWithDisplay: DirectoryEntry = {
      id: "10101010-1010-1010-1010-101010101010",
      username: "juan.requester",
      displayName: "Juan Dela Cruz",
    };
    const entryUsernameOnly: DirectoryEntry = {
      id: "20202020-2020-2020-2020-202020202020",
      username: "mark.technician",
      displayName: null,
    };

    expect(formatDirectoryEntryLabel(entryWithDisplay)).toBe("Juan Dela Cruz (juan.requester)");
    expect(formatDirectoryEntryLabel(entryUsernameOnly)).toBe("mark.technician");
    expect(buildDirectorySearchUrl("requesters", "  juan  ", 25)).toBe(
      "/api/v1/directory/requesters?limit=25&q=juan"
    );
    expect(buildDirectorySearchUrl("technicians", "", 50)).toBe(
      "/api/v1/directory/technicians?limit=25"
    );

    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: true,
      status: 200,
      headers: new Headers(),
      json: async () => ({ items: [entryWithDisplay, entryUsernameOnly] }),
    });
    globalThis.fetch = fetchMock as typeof fetch;

    const results = await fetchDirectoryEntries("requesters", "juan");
    expect(results).toEqual([entryWithDisplay, entryUsernameOnly]);
    expect(fetchMock).toHaveBeenCalledWith(
      "/api/v1/directory/requesters?limit=20&q=juan",
      expect.objectContaining({ method: "GET", credentials: "include" })
    );

    const createReq: CreateTicketRequest = {
      title: "Label printer offline",
      description: "No response on USB port",
      sourceChannel: "Phone",
      requesterId: entryWithDisplay.id,
      equipmentReference: "GT-IT-0014",
      location: "Warehouse Bay 3",
      department: "Logistics",
    };
    expect(createReq.equipmentReference).toBe("GT-IT-0014");

    const ticketWithPending: Ticket = {
      id: "30303030-3030-3030-3030-303030303030",
      requesterId: entryWithDisplay.id,
      reportedBy: "mark.technician",
      technicianId: entryUsernameOnly.id,
      title: createReq.title,
      description: createReq.description,
      sourceChannel: "Phone",
      status: "InProgress",
      version: 2,
      createdAt: "2026-12-10T00:00:00Z",
      equipmentReference: createReq.equipmentReference,
      location: createReq.location,
      department: createReq.department,
      pendingReason: "WaitingForParts",
      pendingNote: "Replacement power brick on order",
    };
    expect(PENDING_REASON_LABELS[ticketWithPending.pendingReason!]).toBe("Waiting for parts");

    const unassignedPage: UnassignedTicketPage = {
      items: [
        {
          id: ticketWithPending.id,
          title: ticketWithPending.title,
          sourceChannel: "WalkIn",
          status: "Open",
          createdAt: ticketWithPending.createdAt,
          version: 1,
          equipmentReference: "GT-IT-0014",
          location: "Warehouse Bay 3",
          department: "Logistics",
        },
      ],
      nextCursor: null,
    };
    expect(unassignedPage.items[0].department).toBe("Logistics");

    const diag: Diagnosis = {
      id: "40404040-4040-4040-4040-404040404040",
      ticketId: ticketWithPending.id,
      workCycle: 1,
      verifiedBy: entryUsernameOnly.id,
      text: "Loose USB cable reseated",
      evidence: "Test receipt printed",
      causeStatus: "ConfirmedCause",
      outcomeStatus: "VerifiedResolved",
      at: "2026-12-10T01:00:00Z",
    };
    expect(CAUSE_STATUS_LABELS[diag.causeStatus as keyof typeof CAUSE_STATUS_LABELS]).toBe(
      "Confirmed cause"
    );
    expect(OUTCOME_STATUS_LABELS[diag.outcomeStatus as keyof typeof OUTCOME_STATUS_LABELS]).toBe(
      "Problem fixed"
    );
  });

  it("formats causeStatus and outcomeStatus with specific verified labels only for explicit API values and neutral legacy fallback otherwise", () => {
    expect(formatCauseStatusLabel("ConfirmedCause")).toBe("Confirmed cause");
    expect(formatCauseStatusLabel("CauseUnconfirmed")).toBe("Cause not confirmed");
    expect(formatCauseStatusLabel("NotApplicable")).toBe("Not applicable (setup / maintenance)");
    expect(formatOutcomeStatusLabel("VerifiedResolved")).toBe("Problem fixed");
    expect(formatOutcomeStatusLabel("WorkaroundApplied")).toBe("Temporary workaround");
    expect(formatOutcomeStatusLabel("NotReproduced")).toBe("Could not reproduce");
    expect(formatOutcomeStatusLabel("Unresolved")).toBe("Still unresolved");

    const unknownValues = ["LegacyUnknown", "Unspecified", "", null, undefined, "FutureValue", "toString", "constructor"];
    for (const value of unknownValues) {
      expect(formatCauseStatusLabel(value)).toBe(LEGACY_UNRECORDED_LABEL);
      expect(formatCauseStatusLabel(value)).not.toBe("Confirmed cause");
      expect(formatOutcomeStatusLabel(value)).toBe(LEGACY_UNRECORDED_LABEL);
      expect(formatOutcomeStatusLabel(value)).not.toBe("Problem fixed");
    }

    expect(isValidDiagnosisPayload(null)).toBe(false);
    expect(isValidDiagnosisPayload({})).toBe(false);
    expect(isValidDiagnosisPayload({ id: "", text: "check" })).toBe(false);
    expect(isValidDiagnosisPayload({ id: "diag-1", text: "" })).toBe(false);
    expect(getVisibleTechnicalSummary({ findings: "bench", verifiedDiagnosisId: "diag-1" }, {} as Diagnosis, true).diagnosis).toBeNull();
  });

  it("checks isExplicitDiagnosisVerification strictly for explicit pairs and rejects legacy, mixed, null, unknown, and prototype keys", () => {
    expect(LEGACY_UNKNOWN_STATUS).toBe("LegacyUnknown");
    for (const causeStatus of Object.keys(CAUSE_STATUS_LABELS)) {
      for (const outcomeStatus of Object.keys(OUTCOME_STATUS_LABELS)) {
        expect(isExplicitDiagnosisVerification({ causeStatus, outcomeStatus })).toBe(true);
      }
    }
    expect(isExplicitDiagnosisVerification(null)).toBe(false);
    expect(isExplicitDiagnosisVerification(undefined)).toBe(false);
    const nonExplicitPairs: Array<[string | null | undefined, string | null | undefined]> = [
      [LEGACY_UNKNOWN_STATUS, LEGACY_UNKNOWN_STATUS], ["ConfirmedCause", LEGACY_UNKNOWN_STATUS],
      [LEGACY_UNKNOWN_STATUS, "VerifiedResolved"], [null, null], [undefined, undefined],
      ["ConfirmedCause", null], [null, "VerifiedResolved"], ["", ""],
      ["FutureCause", "VerifiedResolved"], ["ConfirmedCause", "FutureOutcome"],
      ["toString", "VerifiedResolved"], ["ConfirmedCause", "constructor"], ["hasOwnProperty", "__proto__"],
    ];
    for (const [causeStatus, outcomeStatus] of nonExplicitPairs) {
      expect(isExplicitDiagnosisVerification({ causeStatus, outcomeStatus })).toBe(false);
    }
  });

  it("handles 401, 403, 404, 409, 412, and validation errors across claim, assign/handover, pending, diagnosis verification, and directory flows without leaking raw internals", () => {
    const rawLeak = "Npgsql.PostgresException: relation public.tickets stack trace secret";
    const mkErr = (status: number, code?: string) =>
      new ApiError(status, { title: `HTTP ${status}`, status, code, detail: rawLeak });

    const claimCases: Array<[ApiError, string, boolean]> = [
      [mkErr(401, "unauthorized"), "session expired", false],
      [mkErr(403, "claim_forbidden"), "permission to claim", false],
      [mkErr(404, "not_found"), "no longer available to claim", true],
      [mkErr(409, "already_assigned"), "already claimed or assigned", true],
      [mkErr(409, "invalid_transition"), "no longer open for claiming", true],
      [mkErr(409, "idempotency_mismatch"), "previous submission", false],
      [mkErr(412, "stale_version"), "updated before your claim", false],
    ];
    for (const [err, expected, staleItem] of claimCases) {
      const msg = formatClaimCommandError(err);
      expect(msg).toContain(expected);
      expect(msg).not.toMatch(/Npgsql|stack trace/);
      expect(isClaimStaleItemError(err)).toBe(staleItem);
    }
    const claim404Msg = formatClaimCommandError(mkErr(404, "not_found"));
    expect(claim404Msg).not.toMatch(/already claimed|assigned to another|exists/i);

    const commandCases: Array<[string, string]> = [
      [formatTicketCommandError(mkErr(403, "assignment_forbidden")), "Only supervisors can assign"],
      [formatTicketCommandError(mkErr(404, "not_found")), "no longer accessible"],
      [formatTicketCommandError(mkErr(409, "invalid_transition")), "no longer valid for the current status"],
      [formatTicketCommandError(mkErr(412, "stale_version")), "updated elsewhere"],
      [formatTicketCommandError(mkErr(400, "invalid_pending_reason")), "pending reason is not valid"],
      [formatTicketCommandError(mkErr(400, "verification_status_required")), "Select a cause status and verification outcome, then submit again."],
      [formatTicketCommandError(mkErr(409, "diagnosis_required")), "before resolving this request"],
      [formatTicketLoadError(mkErr(404, "not_found")), "does not exist or is not accessible"],
      [formatDirectoryError(mkErr(403)), "permission to search"],
      [formatUnassignedQueueError(mkErr(403, "unassigned_queue_forbidden")), "permission to view the unassigned queue"],
    ];
    for (const [msg, expected] of commandCases) {
      expect(msg).toContain(expected);
      expect(msg).not.toMatch(/Npgsql|stack trace|marked as fixed/);
    }
  });

  describe("apiClient combined timeoutMs and caller AbortSignal", () => {
    afterEach(() => {
      vi.useRealTimers();
      vi.restoreAllMocks();
    });

    it("aborts via timeoutMs even when caller also supplies a non-aborted signal", async () => {
      vi.useFakeTimers();
      const callerController = new AbortController();
      const fetchMock = vi.fn((_url: RequestInfo | URL, init?: RequestInit) => {
        return new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => {
            reject(new DOMException("Aborted", "AbortError"));
          });
        });
      });
      globalThis.fetch = fetchMock as typeof fetch;

      const reqPromise = apiClient("/api/v1/ai/capabilities", {
        method: "GET",
        timeoutMs: 250,
        signal: callerController.signal,
      });

      const assertion = expect(reqPromise).rejects.toThrow(/Aborted/);
      await vi.advanceTimersByTimeAsync(260);
      await assertion;
      expect(callerController.signal.aborted).toBe(false);
    });

    it("aborts immediately when caller signal aborts before timeoutMs", async () => {
      const callerController = new AbortController();
      const fetchMock = vi.fn((_url: RequestInfo | URL, init?: RequestInit) => {
        return new Promise<Response>((_resolve, reject) => {
          if (init?.signal?.aborted) {
            reject(new DOMException("Caller Aborted", "AbortError"));
            return;
          }
          init?.signal?.addEventListener("abort", () => {
            reject(new DOMException("Caller Aborted", "AbortError"));
          });
        });
      });
      globalThis.fetch = fetchMock as typeof fetch;

      const reqPromise = apiClient("/api/v1/ai/capabilities", {
        method: "GET",
        timeoutMs: 10000,
        signal: callerController.signal,
      });
      callerController.abort();

      await expect(reqPromise).rejects.toThrow(/Aborted/);
    });
  });
});
