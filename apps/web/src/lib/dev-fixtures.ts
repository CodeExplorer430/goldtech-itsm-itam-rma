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
    email: "juan.delacruz@goldtech.com.ph",
    displayName: "Juan dela Cruz",
    role: "Employee",
    department: "Logistics",
  },
  technician: {
    id: "usr_tech_002",
    email: "mark.tech@goldtech.com.ph",
    displayName: "Mark Santos (IT Tech)",
    role: "Technician",
    department: "Information Technology",
  },
  assetAdmin: {
    id: "usr_admin_003",
    email: "clara.admin@goldtech.com.ph",
    displayName: "Clara Reyes (Asset Admin)",
    role: "AssetAdmin",
    department: "IT Infrastructure",
  },
  serviceStaff: {
    id: "usr_rma_004",
    email: "anna.rma@goldtech.com.ph",
    displayName: "Anna Lim (RMA Officer)",
    role: "ServiceStaff",
    department: "Customer Service & RMA",
  },
  supervisor: {
    id: "usr_sup_005",
    email: "roberto.sup@goldtech.com.ph",
    displayName: "Roberto Gomez (IT Lead)",
    role: "Supervisor",
    department: "Management",
  },
};

export const INITIAL_TICKETS: Ticket[] = [
  {
    id: "tkt_001",
    ticketNumber: "TKT-2026-00101",
    title: "Barcode scanner not connecting to workstation 3",
    description: "The USB barcode scanner at packing station 3 powers on with red light but does not input barcode numbers into inventory software.",
    category: "Hardware",
    priority: "High",
    status: "InProgress",
    sourceChannel: "EmployeePortal",
    reportedBy: "Juan dela Cruz",
    department: "Logistics",
    assignedTechnician: "Mark Santos",
    createdAt: "2026-11-01T08:30:00Z",
    updatedAt: "2026-11-01T09:15:00Z",
  },
  {
    id: "tkt_002",
    ticketNumber: "TKT-2026-00102",
    title: "Need VPN access profile update for new warehouse location",
    description: "Transferred to North Warehouse branch; cannot reach internal inventory subnet.",
    category: "Network",
    priority: "Medium",
    status: "Submitted",
    sourceChannel: "EmployeePortal",
    reportedBy: "Juan dela Cruz",
    department: "Logistics",
    createdAt: "2026-11-01T11:00:00Z",
    updatedAt: "2026-11-01T11:00:00Z",
  },
  {
    id: "tkt_003",
    ticketNumber: "TKT-2026-00103",
    title: "Walk-in: Receipt printer gear jamming",
    description: "Finance staff walked in reporting invoice printer making loud grinding sound when feeding continuous stationery.",
    category: "Hardware",
    priority: "High",
    status: "Assigned",
    sourceChannel: "WalkIn",
    reportedBy: "Elena Bautista (Finance)",
    department: "Finance",
    assignedTechnician: "Mark Santos",
    createdAt: "2026-11-01T13:20:00Z",
    updatedAt: "2026-11-01T13:45:00Z",
  },
];

export const INITIAL_ASSETS: InternalAsset[] = [
  {
    id: "ast_001",
    serviceTag: "GT-AST-2026-0001",
    opaqueToken: "gtq_v1_8f9e0a2b",
    assetType: "Laptop",
    makeModel: "Dell Latitude 5440",
    serialNumber: "DL-882910-PH",
    specifications: {
      CPU: "Intel Core i5-1335U",
      RAM: "16GB DDR5",
      Storage: "512GB NVMe SSD",
      OS: "Windows 11 Pro",
    },
    assignedToUser: "Juan dela Cruz",
    assignedDepartment: "Logistics",
    location: "Main HQ - Warehouse Office B",
    status: "InService",
    registeredAt: "2026-10-15T10:00:00Z",
    lastInspectionDate: "2026-10-28T14:30:00Z",
  },
  {
    id: "ast_002",
    serviceTag: "GT-AST-2026-0002",
    opaqueToken: "gtq_v1_9c1b3f7a",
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
  {
    id: "ast_003",
    serviceTag: "GT-AST-2026-0003",
    opaqueToken: "gtq_v1_4d8e2c11",
    assetType: "NetworkGear",
    makeModel: "Cisco Catalyst 2960X-48TD",
    serialNumber: "CS-991204-SW",
    specifications: {
      Ports: "48x 1G Ethernet + 2x 10G SFP+",
      PoE: "370W",
    },
    assignedDepartment: "IT Infrastructure",
    location: "Server Room A - Rack 02",
    status: "InService",
    registeredAt: "2026-08-10T14:00:00Z",
    lastInspectionDate: "2026-10-15T09:30:00Z",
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
  {
    id: "rma_002",
    caseNumber: "RMA-2026-00042",
    customerName: "Metro Retail Solutions",
    customerContact: "+63 920 888 4321 / ops@metroretail.com",
    retailerName: "Goldtech Direct Distribution",
    productModel: "Zebra ZD421 Direct Thermal Printer",
    productSerialNumber: "ZB-421-558291",
    reportedFault: "Thermal head not heating evenly; light print on left side of 4x6 labels.",
    intakeCondition: "Good condition, power supply included, roll spindle intact.",
    status: "ReadyForRelease",
    receivedAt: "2026-10-25T14:30:00Z",
  },
];

/**
 * Simulates the backend local Ollama AI endpoint response.
 * Follows doc/ai/ai-documentation-assistant.md:
 * - Never invents diagnoses or symptoms
 * - Supports Taglish and English
 * - Preserves original facts
 * - Flags requiresUserReview = true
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
      refinedTitle: `[Taglish/Pilipino] ${text.slice(0, 40)}...`,
      refinedDescription:
        `Sintomas at Obserbasyon:\n${text}\n\n` +
        `Epekto: Naaapektuhan ang pang-araw-araw na operasyon ng departamento.\n` +
        `Kahilingan: Pagsusuri ng IT Support personnel sa lalong madaling panahon.`,
      warnings: ["Ito ay draft lamang. Pakisuri at i-edit bago gamitin."],
      requiresUserReview: true,
    };
  }

  // English refinement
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
