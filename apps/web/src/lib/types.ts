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

// -------------------------------------------------------------
// Authoritative OpenAPI Schemas (docs/api/openapi-v1.json)
// -------------------------------------------------------------

export interface AssetView {
  id: string;
  serviceTag: string;
  description: string;
  specifications: string;
  condition: string;
  location: string;
  custodianId: string | null;
  technicianId: string | null;
  version: number;
  createdAt: string;
  qrToken?: string | null;
}

export interface RegisterAsset {
  description: string;
  specifications: string;
  condition: string;
  location: string;
}

export interface InspectAsset {
  observation: string;
  conditionObserved: string;
}

export interface CustomerProduct {
  id?: string;
  customerReference: string;
  model: string;
  serialNumber: string;
}

export interface RmaRecord {
  id?: string;
  caseId?: string;
  reference: string;
  recipientReference?: string | null;
  externalApprovalReference?: string | null;
  releasedBy?: string | null;
  releasedAt?: string | null;
}

export type ProductServiceStatus = "Received" | "Assigned" | "Assessing" | "Assessed" | "Released";

export interface ProductServiceCase {
  id: string;
  number: number;
  productId: string;
  intakeBy: string;
  receivedAt: string;
  technicianId?: string | null;
  status: ProductServiceStatus;
  reportedIssue: string;
  intakeCondition: string;
  findings?: string;
  disposition?: string;
  evidence?: string;
  version: number;
}

export interface CaseDto {
  case: ProductServiceCase;
  product: CustomerProduct;
  rma: RmaRecord;
}

export interface IntakeRequest {
  customerReference: string;
  model: string;
  serialNumber: string;
  reportedIssue: string;
  intakeCondition: string;
}

export interface ServiceCommand {
  technicianId?: string | null;
  findings?: string | null;
  disposition?: string | null;
  evidence?: string | null;
  recipientReference?: string | null;
  externalApprovalReference?: string | null;
}

export interface DraftRequest {
  task: string;
  sourceText?: string | null;
  recordId?: string | null;
  sourceVersion?: number | null;
  language?: string;
  recordKind?: string;
}

export interface DraftResponse {
  status: string;
  suggestion?: string | null;
  warnings: string[];
  requiresUserReview: boolean;
  sourceText: string;
  sourceVersion?: number | null;
}

// -------------------------------------------------------------
// UI Models & View Adapters
// -------------------------------------------------------------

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
