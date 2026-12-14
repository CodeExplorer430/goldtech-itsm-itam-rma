export type UserRole =
  | "Requester" | "Technician" | "Supervisor" | "AssetAdmin" | "ServiceStaff" | "AccountAdmin";

export interface UserSession {
  id: string;
  roles: string[];
  username?: string;
  displayName?: string | null;
  department?: string | null;
  supportedOrganization?: string | null;
  site?: string | null;
  accessCategory?: string;
  accessExpiresAt?: string | null;
  reauthenticatedAt?: string | null;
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

export interface DirectoryEntry {
  id: string;
  username: string;
  displayName: string | null;
}

export interface DirectoryPage {
  items: DirectoryEntry[];
}

// -------------------------------------------------------------
// AI Documentation Assistance (POST /api/v1/ai/document-drafts)
// -------------------------------------------------------------

export type AiDraftLanguage = "en" | "fil" | "taglish";

export interface DraftOriginInput {
  sourceText: string;
  reviewAccepted: boolean;
}

export interface AcceptedDraftOrigin {
  id: string;
  ticketId: string;
  actorId: string;
  operation: string;
  sourceText: string;
  acceptedText: string;
  acceptedTicketVersion: number;
  at: string;
}

export interface DraftOriginPage {
  items: AcceptedDraftOrigin[];
  nextCursor: string | null;
}

export interface DraftCapability {
  enabled: boolean;
  external?: boolean;
  qualified?: boolean;
  consentRequired?: boolean;
}

export interface DraftRequest {
  task: string;
  sourceText?: string | null;
  recordId?: string | null;
  sourceVersion?: number | null;
  language?: AiDraftLanguage | string;
  recordKind?: string;
  externalProcessingConsent?: boolean;
}

export interface DraftProvenance {
  provider: string;
  external: boolean;
  model: string;
  modelVersion: string | null;
  generatedAt: string;
  durationMs: number | string;
  qualification?: string;
  reviewStatus?: string;
  editPolicy?: string | null;
}

export type DraftResponseStatus = "suggested" | "needs_clarification" | "unavailable";

export interface DraftResponse {
  status: DraftResponseStatus;
  suggestion: string | null;
  warnings: string[];
  requiresUserReview: boolean;
  sourceText: string;
  sourceVersion: number | null;
  provenance?: DraftProvenance | null;
}

// -------------------------------------------------------------
// ITSM Helpdesk Tickets (/api/v1/tickets)
// -------------------------------------------------------------

export type TicketStatus = "Open" | "Assigned" | "InProgress" | "Resolved" | "Closed";
export type TicketSource = "Web" | "Phone" | "Viber" | "WalkIn" | "VoIP";
export type IntakeChannel = TicketSource;

export type PendingReason =
  | "WaitingForParts"
  | "WaitingForEmployee"
  | "WaitingForExternalApproval"
  | "WaitingForVendor"
  | "FurtherCheckingNeeded";

export type CauseStatus = "ConfirmedCause" | "CauseUnconfirmed" | "NotApplicable";
export type DiagnosisCauseStatus = CauseStatus | "LegacyUnknown";

export type OutcomeStatus =
  | "VerifiedResolved"
  | "WorkaroundApplied"
  | "NotReproduced"
  | "Unresolved";
export type DiagnosisOutcomeStatus = OutcomeStatus | "LegacyUnknown";

export interface Ticket {
  id: string;
  requesterId: string;
  reportedBy: string;
  technicianId: string | null;
  title: string;
  description: string;
  sourceChannel: TicketSource;
  status: TicketStatus;
  version: number;
  createdAt: string;
  findings?: string | string[] | null;
  workCycle?: number;
  verifiedDiagnosisId?: string | null;
  equipmentReference?: string | null;
  location?: string | null;
  department?: string | null;
  pendingReason?: PendingReason | null;
  pendingNote?: string | null;
}

export interface UnassignedTicketSummary {
  id: string;
  title: string;
  sourceChannel: TicketSource;
  status: TicketStatus;
  createdAt: string;
  version: number;
  equipmentReference: string | null;
  location: string | null;
  department: string | null;
}

export interface UnassignedTicketPage {
  items: UnassignedTicketSummary[];
  nextCursor: string | null;
}

export interface ClaimTicketRequest {
  note?: string | null;
}

export interface TicketEvent {
  id: number;
  ticketId: string;
  actorId: string;
  action: string;
  text: string | null;
  at: string;
}

export interface TicketPage {
  items: Ticket[];
  nextCursor: string | null;
}

export type TicketListResponse = TicketPage;

export interface HistoryPage {
  items: TicketEvent[];
  nextCursor: number | null;
}

export type TicketHistoryResponse = HistoryPage;

export interface CreateTicketRequest {
  title: string;
  description: string;
  sourceChannel?: TicketSource;
  requesterId?: string | null;
  draftOrigin?: DraftOriginInput | null;
  equipmentReference?: string | null;
  location?: string | null;
  department?: string | null;
}

export interface TicketCommand {
  technicianId?: string | null;
  text?: string | null;
  draftOrigin?: DraftOriginInput | null;
}

export interface Diagnosis {
  id: string;
  ticketId: string;
  workCycle: number;
  verifiedBy: string;
  text: string;
  evidence: string;
  causeStatus: DiagnosisCauseStatus;
  outcomeStatus: DiagnosisOutcomeStatus;
  explicitVerification?: boolean;
  at: string;
}

export interface DiagnosisRequest {
  diagnosis: string;
  evidence: string;
  causeStatus: CauseStatus;
  outcomeStatus: OutcomeStatus;
}

export interface FindingsRequest {
  text: string;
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

// -------------------------------------------------------------
// Internal IT Asset Management (/api/v1/assets)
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

export interface AssetPage {
  items: AssetView[];
  nextCursor: string | null;
}

export interface RegisterAsset {
  description: string;
  specifications: string;
  condition: string;
  location: string;
}

export interface TransferCustody {
  userId: string | null;
  note?: string | null;
}

export interface AssignAssetTechnician {
  technicianId: string | null;
  note?: string | null;
}

export interface AssetEvent {
  id: number;
  assetId: string;
  actorId: string;
  action: string;
  previousUserId: string | null;
  newUserId: string | null;
  note: string | null;
  version: number;
  at: string;
}

export interface AssetHistoryPage {
  items: AssetEvent[];
  nextCursor: number | null;
}

export interface InstalledComponentView {
  installationId: string;
  componentId: string;
  category: string;
  serialNumber: string | null;
  slot: string;
  installedBy: string;
  installedAt: string;
}

export interface ComponentPage {
  items: InstalledComponentView[];
  nextCursor: string | null;
}

export interface NewComponent {
  category: string;
  serialNumber?: string | null;
}

export interface ChangeComponent {
  notes: string;
  removedInstallationId?: string | null;
  installedComponentId?: string | null;
  newComponent?: NewComponent | null;
  slot?: string | null;
}

export interface ComponentChange {
  id: number;
  assetId: string;
  actorId: string;
  removedInstallationId: string | null;
  installedInstallationId: string | null;
  notes: string;
  at: string;
}

export interface ComponentChangePage {
  items: ComponentChange[];
  nextCursor: number | null;
}

export interface InspectAsset {
  observation: string;
  conditionObserved: string;
}

export interface AssetInspection {
  id: number;
  assetId: string;
  actorId: string;
  observation: string;
  conditionObserved: string;
  at: string;
}

export interface InspectionPage {
  items: AssetInspection[];
  nextCursor: number | null;
}

export interface ReportAsset {
  id: string;
  serviceTag: string;
  description: string;
  specifications: string;
  condition: string;
  location: string;
  custodianId: string | null;
  technicianId: string | null;
}

export interface ReportCoverage {
  mode: string;
  limit: number;
  componentAfter: string | null;
  inspectionAfter: number | null;
  changeAfter: number | null;
}

export interface PhysicalReportFields {
  technicianSignature: string;
  requesterSignature: string;
  approval: string;
}

export interface AssetTechnicalReport {
  asset: ReportAsset;
  sourceAssetVersion: number;
  generatedAt: string;
  coverage: ReportCoverage;
  currentComponents: ComponentPage;
  inspections: InspectionPage;
  componentChanges: ComponentChangePage;
  physicalFields: PhysicalReportFields;
}

// -------------------------------------------------------------
// Product Service & RMA (/api/v1/product-service-cases)
// -------------------------------------------------------------

export type ProductServiceStatus =
  | "Received"
  | "Assigned"
  | "Assessing"
  | "Assessed"
  | "Released";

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
  assessmentReconfirmationRequired?: boolean;
  version: number;
}

export interface CaseDto {
  case: ProductServiceCase;
  product: CustomerProduct;
  rma: RmaRecord;
}

export interface CasePage {
  items: CaseDto[];
  nextCursor: number | null;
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
  reason?: string | null;
  findings?: string | null;
  disposition?: string | null;
  evidence?: string | null;
  recipientReference?: string | null;
  externalApprovalReference?: string | null;
}

export interface ProductServiceEvent {
  id: number;
  caseId: string;
  actorId: string;
  action: string;
  status: string;
  detail: string | null;
  at: string;
}

export interface ServiceHistoryPage { items: ProductServiceEvent[]; nextCursor: number | null; }
export interface ServiceReport { record: CaseDto; physicalSignature: string; approvalSignature: string; isDraft: boolean; }
export type * from "./reports-types";
export type * from "./account-types";
