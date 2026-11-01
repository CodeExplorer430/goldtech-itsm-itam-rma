export type UserRole = "Requester" | "Technician" | "Supervisor";

export interface UserSession {
  id: string;
  roles: string[];
  username?: string;
}

export type TicketStatus = "Open" | "Assigned" | "InProgress" | "Resolved" | "Closed";
export type IntakeChannel = "Web" | "Phone" | "Viber" | "WalkIn" | "VoIP";

export interface Ticket {
  id: string;
  requesterId: string;
  reportedBy: string;
  technicianId: string | null;
  title: string;
  description: string;
  sourceChannel: IntakeChannel;
  status: TicketStatus;
  version: number;
  createdAt: string;
  findings?: string | null;
  workCycle?: number;
  verifiedDiagnosisId?: string | null;
}

export interface TicketEvent {
  id: number;
  ticketId: string;
  actorId: string;
  action: string;
  text: string | null;
  at: string;
}

export interface TicketListResponse {
  items: Ticket[];
  nextCursor: string | null;
}

export interface TicketHistoryResponse {
  items: TicketEvent[];
  nextCursor: number | null;
}

export interface CreateTicketRequest {
  title: string;
  description: string;
  sourceChannel?: IntakeChannel;
  requesterId?: string; // Only valid for supervisor manual intake
}

export interface AssignTicketRequest {
  technicianId: string;
}

export interface TicketWorklogRequest {
  text: string;
}

export interface ResolveTicketRequest {
  text: string;
}

export interface CsrfResponse {
  token: string;
}

export interface ProblemDetails {
  type?: string;
  title: string;
  status: number;
  detail?: string;
  instance?: string;
  code?: string;
  correlationId?: string;
  errors?: Record<string, string[]>;
}

// Scheduled Future Domain Entities (Milestones C and E)
export type AssetType = "Laptop" | "Desktop" | "Monitor" | "Printer" | "NetworkGear" | "Other";
export type AssetStatus = "InService" | "InRepair" | "Reserved" | "Decommissioned";

export interface InternalAsset {
  id: string;
  serviceTag: string;
  opaqueToken: string;
  assetType: AssetType;
  makeModel: string;
  serialNumber: string;
  specifications: Record<string, string>;
  assignedDepartment: string;
  assignedToUser?: string;
  location: string;
  status: AssetStatus;
  registeredAt: string;
  lastInspectionDate?: string;
}

export type RmaStatus = "Received" | "UnderAssessment" | "AwaitingParts" | "Repaired" | "ReadyForRelease" | "Released";

export interface CustomerRmaCase {
  id: string;
  caseNumber: string;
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
