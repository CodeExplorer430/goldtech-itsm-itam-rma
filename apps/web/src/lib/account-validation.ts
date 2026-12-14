import { ApiError, formatApiError } from "./api-client";
import { AccessCategory, OrdinaryRole, VerificationChannel } from "./types";

export const VERIFICATION_CHANNELS: readonly VerificationChannel[] = [
  "WalkIn",
  "Phone",
  "VoIP",
  "Viber",
  "Other",
] as const;

export const ORDINARY_ROLES: readonly OrdinaryRole[] = [
  "Requester",
  "Technician",
  "Supervisor",
  "AssetAdmin",
  "ServiceStaff",
] as const;

export const ACCESS_CATEGORIES: readonly AccessCategory[] = [
  "Employee",
  "Intern",
  "Contractor",
  "Affiliated",
] as const;

export const PASSWORD_MIN_LENGTH = 15;
export const PASSWORD_MAX_LENGTH = 1024;
export const USERNAME_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._@+-]{2,119}$/;

export function validateUsernameClient(username: string): string | null {
  const trimmed = username.trim();
  if (!trimmed || !USERNAME_PATTERN.test(trimmed)) {
    return "Username must be 3 to 120 characters, start with a letter or number, and use only letters, numbers, or . _ @ + -.";
  }
  return null;
}

export function validateNewPasswordClient(
  newPassword: string,
  confirmPassword: string,
  username?: string
): string | null {
  if (!newPassword) {
    return "Please enter a new password.";
  }
  if (newPassword.includes("\u0000")) {
    return "Password contains unsupported characters.";
  }
  if (newPassword.length < PASSWORD_MIN_LENGTH) {
    return `Password must be at least ${PASSWORD_MIN_LENGTH} characters long (NIST SP 800-63B-4).`;
  }
  if (newPassword.length > PASSWORD_MAX_LENGTH) {
    return `Password must be at most ${PASSWORD_MAX_LENGTH} characters long.`;
  }
  if (!newPassword.trim()) {
    return "Password cannot consist only of spaces.";
  }
  if (new Set(newPassword).size <= 2) {
    return "Choose a stronger passphrase rather than repeated characters.";
  }
  if (username) {
    const trimmed = username.trim().toLowerCase();
    const lowerPw = newPassword.toLowerCase();
    const localPart = trimmed.split("@", 2)[0] ?? "";
    if (
      (trimmed.length >= 4 && lowerPw.includes(trimmed)) ||
      (localPart.length >= 4 && lowerPw.includes(localPart))
    ) {
      return "Password must not contain your username.";
    }
  }
  if (newPassword !== confirmPassword) {
    return "New password and confirmation do not match.";
  }
  return null;
}

export function isReauthenticationRequired(err: unknown): boolean {
  return (
    err instanceof ApiError &&
    err.status === 403 &&
    err.code === "reauthentication_required"
  );
}

export function isWrongPasswordError(err: unknown): boolean {
  return (
    err instanceof ApiError &&
    (err.code === "invalid_current_password" || err.code === "invalid_credentials")
  );
}

export type PasswordAuthErrorOutcome =
  | { kind: "session_expired" }
  | { kind: "error"; message: string };

export function classifyPasswordAuthError(
  err: unknown,
  options: {
    wrongPasswordMessage: string;
    fallbackMessage: string;
    networkErrorMessage: string;
    rateLimitMessage?: string;
  }
): PasswordAuthErrorOutcome {
  if (err instanceof ApiError) {
    if (isWrongPasswordError(err)) {
      return { kind: "error", message: options.wrongPasswordMessage };
    }
    if (err.status === 401) {
      return { kind: "session_expired" };
    }
    if (err.status === 429 && options.rateLimitMessage) {
      return { kind: "error", message: options.rateLimitMessage };
    }
    if (err.code === "password_compromised") {
      return {
        kind: "error",
        message:
          "That password is too common or known to be compromised. Choose a unique 15+ character passphrase.",
      };
    }
    return { kind: "error", message: formatApiError(err, options.fallbackMessage) };
  }
  return { kind: "error", message: options.networkErrorMessage };
}

export const ACCOUNT_ERROR_LABELS: Record<string, string> = {
  verification_required:
    "Confirm that you verified this employee's identity through an approved workplace channel before issuing a password reset code.",
  concurrent_account_change:
    "This account was modified by another action. Refresh the account details and try again.",
};

export function formatAccountAdminError(err: unknown, fallbackMessage: string): string {
  if (err instanceof ApiError && err.code && ACCOUNT_ERROR_LABELS[err.code]) {
    return ACCOUNT_ERROR_LABELS[err.code];
  }
  return formatApiError(err, fallbackMessage);
}

export function formatRedeemError(
  err: unknown,
  mode: "reset" | "activate"
): string {
  if (err instanceof ApiError) {
    if (err.status === 429) {
      return "Too many attempts right now. Please wait a moment and try again.";
    }
    switch (err.code) {
      case "password_too_short":
        return `New password must be at least ${PASSWORD_MIN_LENGTH} characters long.`;
      case "password_too_long":
        return `New password must be ${PASSWORD_MAX_LENGTH} characters or fewer.`;
      case "password_blank":
        return "New password cannot be blank or spaces only.";
      case "password_too_weak":
        return "Choose a stronger passphrase rather than repeated characters.";
      case "password_compromised":
        return "That password is too common or known to be compromised. Choose a unique 15+ character passphrase.";
      case "password_contains_username":
        return "New password must not contain your username.";
      default:
        break;
    }
  }
  return mode === "activate"
    ? "Account activation could not be completed. Verify your username, one-time activation code, and password, or contact an Account Administrator for a new code."
    : "Password reset could not be completed. Verify your username, one-time reset code, and password, or request a new code from an Account Administrator.";
}

const SECURITY_ACTION_LABELS: Record<string, string> = {
  login: "Signed in",
  logout: "Signed out",
  logout_all: "Signed out all sessions",
  reauthenticated: "Password confirmed for admin action",
  reauthentication_failed: "Password confirmation failed",
  password_changed: "Password changed",
  password_change_failed: "Password change failed",
  password_reset_issued: "Password reset code issued",
  password_reset_completed: "Password reset completed",
  password_reset_failed: "Password reset attempt failed",
  account_created: "Account created",
  account_updated: "Account profile updated",
  activation_issued: "Activation code issued",
  activation_completed: "Account activated",
  activation_failed: "Account activation attempt failed",
  account_unlocked: "Account unlocked",
  account_disabled: "Account disabled",
  account_reactivated: "Account reactivated",
  roles_updated: "Roles updated",
  sessions_revoked: "Active sessions revoked",
  access_expired_denied: "Expired access blocked",
  protected_account_denied: "Protected account action blocked",
  provision: "Account provisioned by operator",
  operator_promoted_account_admin: "Promoted to AccountAdmin (operator)",
  operator_demoted_account_admin: "Demoted from AccountAdmin (operator)",
  operator_reset_password: "Password reset (operator)",
  operator_disabled_account: "Account disabled (operator)",
  operator_enabled_account: "Account enabled (operator)",
  operator_unlocked_account: "Account unlocked (operator)",
  operator_protected_updated: "Protected flag updated (operator)",
};

export function formatSecurityEventAction(action: string): string {
  return SECURITY_ACTION_LABELS[action] ?? action.replace(/_/g, " ");
}

export function formatSecurityEventActor(ev: {
  action: string;
  actorId: string;
  targetUserId: string | null;
  detail: string | null;
}): string {
  // Classify Infrastructure Operator strictly by trusted server-emitted operator action names
  // so untrusted user-supplied detail/reason text can never spoof operator attribution.
  if (ev.action === "provision" || ev.action.startsWith("operator_")) {
    return "Infrastructure Operator (CLI)";
  }
  if (ev.targetUserId && ev.actorId !== ev.targetUserId) {
    return "Account Administrator";
  }
  return "Self";
}
