import { describe, it, expect } from "vitest";
import { isValidQrToken } from "../api-client";
import {
  AssetPage,
  AssetTechnicalReport,
  AssetView,
  CaseDto,
  CasePage,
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
});
