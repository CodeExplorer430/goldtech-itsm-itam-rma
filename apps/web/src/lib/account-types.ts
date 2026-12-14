export type AccessCategory = "Employee" | "Intern" | "Contractor" | "Affiliated";

export type OrdinaryRole =
  | "Requester"
  | "Technician"
  | "Supervisor"
  | "AssetAdmin"
  | "ServiceStaff";

export type AccountStatusFilter =
  | "active"
  | "disabled"
  | "pending"
  | "expired"
  | "locked";

export interface AccountSummary {
  id: string;
  username: string;
  displayName: string | null;
  department: string | null;
  supportedOrganization: string | null;
  site: string | null;
  accessCategory: AccessCategory | string;
  accessExpiresAt: string | null;
  enabled: boolean;
  pendingActivation: boolean;
  isLockedOut: boolean;
  isProtected: boolean;
  accountVersion: number;
  roles: string[];
}

export interface AccountPage {
  items: AccountSummary[];
  nextCursor: string | null;
}

export interface AccountResponsibilities {
  activeTickets: number;
  pendingTickets: number;
  assignedAssets: number;
  custodyAssets: number;
  assignedRmaCases: number;
  activeSessions: number;
}

export interface CreateAccountRequest {
  username: string;
  displayName?: string | null;
  department?: string | null;
  supportedOrganization?: string | null;
  site?: string | null;
  accessCategory?: AccessCategory | string | null;
  accessExpiresAt?: string | null;
  roles?: OrdinaryRole[] | null;
}

export interface CreateAccountResponse {
  account: AccountSummary;
  activationCode: string;
  expiresAt: string;
}

export interface UpdateAccountRequest {
  displayName?: string | null;
  department?: string | null;
  supportedOrganization?: string | null;
  site?: string | null;
  accessCategory?: AccessCategory | string | null;
  accessExpiresAt?: string | null;
  clearAccessExpiresAt?: boolean;
}

export interface UpdateRolesRequest {
  roles: OrdinaryRole[];
}

export interface AccountActionReasonRequest {
  reason?: string | null;
}

export interface ReactivateAccountRequest {
  reason?: string | null;
  accessExpiresAt?: string | null;
  clearAccessExpiresAt?: boolean;
}

export interface IssuedCodeResponse {
  code: string;
  expiresAt: string;
  purpose: "activation" | "password_reset" | string;
}

export interface DisableAccountResponse {
  account: AccountSummary;
  outstandingResponsibilities: AccountResponsibilities;
}

export interface SecurityEventItem {
  id: number;
  actorId: string;
  targetUserId: string | null;
  action: string;
  result: string;
  detail: string | null;
  at: string;
}

export interface SecurityEventPage {
  items: SecurityEventItem[];
}

export interface ReauthenticateResponse {
  reauthenticatedAt: string;
  expiresAt: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface RedeemCredentialRequest {
  username: string;
  code: string;
  newPassword: string;
}

export type VerificationChannel = "WalkIn" | "Phone" | "VoIP" | "Viber" | "Other";

export interface IssuePasswordResetRequest {
  verificationConfirmed: true;
  verificationChannel?: VerificationChannel;
  reason?: string;
}
