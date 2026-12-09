import { describe, it, expect, vi, afterEach } from "vitest";
import { apiClient, isValidQrToken } from "../api-client";
import {
  canPerformTechnicianActions,
  canReadTicketTechnical,
  formatTicketFindings,
  getTicketEventDisplay,
  getVisibleTechnicalSummary,
} from "../../routes/EmployeePortal/TicketDetail";
import {
  AssetPage,
  AssetTechnicalReport,
  AssetView,
  CaseDto,
  CasePage,
  Diagnosis,
  IntakeRequest,
  RegisterAsset,
  ServiceCommand,
  ServiceReport,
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
