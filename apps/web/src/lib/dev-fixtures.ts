import {
  Ticket,
  InternalAsset,
  CustomerRmaCase,
  AiDraftRequest,
  AiDraftResponse,
  UserSession,
} from "./types";

export const SEED_USERS: Record<string, UserSession> = {
  employee: {
    id: "usr_emp_001",
    username: "juan.employee",
    roles: ["Employee"],
  },
  technician: {
    id: "usr_tech_002",
    username: "mark.tech",
    roles: ["Technician"],
  },
  supervisor: {
    id: "usr_sup_005",
    username: "roberto.supervisor",
    roles: ["Supervisor", "Technician"],
  },
};

export const INITIAL_TICKETS: Ticket[] = [
  {
    id: "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    requesterId: "usr_emp_001",
    reportedBy: "juan.employee",
    technicianId: "usr_tech_002",
    title: "Barcode scanner not connecting to workstation 3",
    description: "The USB barcode scanner at packing station 3 powers on with red light but does not input barcode numbers into inventory software.",
    sourceChannel: "Web",
    status: "InProgress",
    version: 2,
    createdAt: "2026-11-01T08:30:00Z",
  },
  {
    id: "b2c3d4e5-f6a7-8901-bcde-f12345678901",
    requesterId: "usr_emp_001",
    reportedBy: "juan.employee",
    technicianId: null,
    title: "Need VPN access profile update for new warehouse location",
    description: "Transferred to North Warehouse branch; cannot reach internal inventory subnet.",
    sourceChannel: "Web",
    status: "Open",
    version: 1,
    createdAt: "2026-11-01T11:00:00Z",
  },
  {
    id: "c3d4e5f6-a7b8-9012-cdef-123456789012",
    requesterId: "usr_sup_005",
    reportedBy: "roberto.supervisor",
    technicianId: "usr_tech_002",
    title: "Walk-in: Receipt printer gear jamming",
    description: "Finance staff walked in reporting invoice printer making loud grinding sound when feeding continuous stationery.",
    sourceChannel: "WalkIn",
    status: "Assigned",
    version: 1,
    createdAt: "2026-11-01T13:20:00Z",
  },
];

export const INITIAL_ASSETS: InternalAsset[] = [
  {
    id: "ast_001",
    serviceTag: "GT-AST-2026-0001",
    opaqueToken: "gtq_v1_00000000-0000-0000-0000-000000000001",
    assetType: "Laptop",
    makeModel: "Dell Latitude 5440",
    serialNumber: "DL-882910-PH",
    specifications: {
      CPU: "Intel Core i5-1335U",
      RAM: "16GB DDR5",
      Storage: "512GB NVMe SSD",
      OS: "Windows 11 Pro",
    },
    assignedToUser: "juan.employee",
    assignedDepartment: "Logistics",
    location: "Main HQ - Warehouse Office B",
    status: "InService",
    registeredAt: "2026-10-15T10:00:00Z",
    lastInspectionDate: "2026-10-28T14:30:00Z",
  },
  {
    id: "ast_002",
    serviceTag: "GT-AST-2026-0002",
    opaqueToken: "gtq_v1_00000000-0000-0000-0000-000000000002",
    assetType: "Desktop",
    makeModel: "HP ProDesk 400 G9",
    serialNumber: "HP-304912-MNL",
    specifications: {
      CPU: "Intel Core i7-12700",
      RAM: "32GB DDR4",
      Storage: "1TB NVMe",
      OS: "Windows 11 Pro",
    },
    assignedDepartment: "Accounting",
    location: "Main HQ - 2nd Floor Finance",
    status: "InService",
    registeredAt: "2026-09-01T09:00:00Z",
    lastInspectionDate: "2026-10-20T11:00:00Z",
  },
];

export const INITIAL_RMA_CASES: CustomerRmaCase[] = [
  {
    id: "rma_001",
    caseNumber: "RMA-2026-00041",
    customerName: "Silicon Valley Tech Corp",
    customerContact: "+63 917 555 1234 / purchasing@svtech.ph",
    retailerName: "Octagon Computer Superstore",
    productModel: "Asus ROG Swift PG279QM 240Hz",
    productSerialNumber: "SN-ASUS-9920141",
    reportedFault: "Screen flickers black intermittently after 10 minutes of operation via DisplayPort.",
    intakeCondition: "Original box present, minor scratches on monitor base, power brick included.",
    status: "UnderAssessment",
    receivedAt: "2026-10-30T10:15:00Z",
  },
];

/**
 * Simulates local AI refinement for dev preview according to safety contract:
 * - Does not invent diagnoses
 * - Supports Taglish and English
 * - Requires explicit human review before applying
 */
export function simulateAiTicketRefinement(req: AiDraftRequest): AiDraftResponse {
  const text = req.sourceText.trim();
  if (text.length < 10) {
    return {
      status: "needs_clarification",
      warnings: ["Source description is too brief. Please include specific symptoms or error messages."],
      requiresUserReview: true,
    };
  }

  if (req.language === "fil") {
    return {
      status: "success",
      refinedTitle: text.length > 50 ? `${text.slice(0, 47)}...` : text,
      refinedDescription:
        `Sintomas at Obserbasyon:\n${text}\n\n` +
        `Epekto: Naaapektuhan ang pang-araw-araw na operasyon ng departamento.\n` +
        `Kahilingan: Pagsusuri ng IT Support personnel sa lalong madaling panahon.`,
      warnings: ["Ito ay draft lamang. Pakisuri at i-edit bago gamitin."],
      requiresUserReview: true,
    };
  }

  return {
    status: "success",
    refinedTitle: text.length > 50 ? `${text.slice(0, 47)}...` : text,
    refinedDescription:
      `Reported Symptom:\n${text}\n\n` +
      `Operational Impact: Impedes ongoing staff workflow.\n` +
      `Requested Action: Technical assessment and troubleshooting by assigned IT staff.`,
    warnings: ["AI-generated draft for clarity only. Verify all symptoms before submission."],
    requiresUserReview: true,
  };
}
