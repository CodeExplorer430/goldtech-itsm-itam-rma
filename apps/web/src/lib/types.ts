export type UserRole = "Employee" | "Technician" | "AssetAdmin" | "ServiceStaff" | "Supervisor";

export interface UserSession {
  id: string;
  email: string;
  displayName: string;
  role: UserRole;
  department: string;
}

export type TicketStatus = "Submitted" | "Assigned" | "InProgress" | "PendingParts" | "Resolved" | "Closed" | "Cancelled";
export type TicketPriority = "Low" | "Medium" | "High" | "Urgent";
export type IntakeChannel = "EmployeePortal" | "Viber" | "VoIP" | "Phone" | "WalkIn";

export interface Ticket {
  id: string;
  ticketNumber: string;
  title: string;
  description: string;
  category: string;
  priority: TicketPriority;
  status: TicketStatus;
  sourceChannel: IntakeChannel;
  reportedBy: string;
  department: string;
  assignedTechnician?: string;
  resolutionNotes?: string;
  createdAt: string;
  updatedAt: string;
}

export type AssetType = "Laptop" | "Desktop" | "Monitor" | "Printer" | "NetworkGear" | "Other";
export type AssetStatus = "InService" | "InRepair" | "Reserved" | "Decommissioned";

export interface InternalAsset {
  id: string;
  serviceTag: string; // e.g. "GT-AST-2026-0001"
  opaqueToken: string; // QR target e.g. "gtq_v1_8f9e0a2"
  assetType: AssetType;
  makeModel: string;
  serialNumber: string;
  specifications: Record<string, string>;
  assignedToUser?: string;
  assignedDepartment: string;
  location: string;
  status: AssetStatus;
  registeredAt: string;
  lastInspectionDate?: string;
}

export type RmaStatus = "Received" | "UnderAssessment" | "AwaitingParts" | "Repaired" | "ReadyForRelease" | "Released";

export interface CustomerRmaCase {
  id: string;
  caseNumber: string; // e.g. "RMA-2026-0042"
  customerName: string;
  customerContact: string;
  retailerName?: string;
  productModel: string;
  productSerialNumber: string;
  reportedFault: string;
  intakeCondition: string;
  status: RmaStatus;
  receivedAt: string;
  releasedAt?: string;
  releasedTo?: string;
  releaseNotes?: string;
}

export type AiDraftLanguage = "en" | "fil";

export interface AiDraftRequest {
  task: "refine_ticket";
  sourceText: string;
  language: AiDraftLanguage;
}

export interface AiDraftResponse {
  status: "success" | "needs_clarification";
  refinedTitle?: string;
  refinedDescription?: string;
  warnings?: string[];
  requiresUserReview: true;
}

export interface InspectionNote {
  id: string;
  assetId: string;
  technicianName: string;
  conditionRating: "Good" | "Fair" | "Poor" | "NeedsRepair";
  observations: string;
  powerTestPassed: boolean;
  cleanlinessPassed: boolean;
  timestamp: string;
}

export interface ProblemDetails {
  type?: string;
  title: string;
  status: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
}
