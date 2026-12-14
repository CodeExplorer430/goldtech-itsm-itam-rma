import React, { useCallback, useEffect, useState } from "react";
import {
  Activity,
  KeyRound,
  LogOut,
  RefreshCw,
  Shield,
  UserCheck,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  PASSWORD_MIN_LENGTH,
  changeOwnPassword,
  classifyPasswordAuthError,
  formatSecurityEventAction,
  formatSecurityEventActor,
  getOwnSecurityEvents,
  validateNewPasswordClient,
} from "../../lib/accounts-api";
import { formatApiError } from "../../lib/api-client";
import { SecurityEventItem } from "../../lib/types";
import { PasswordInput } from "../../components/auth/PasswordInput";
import { Alert } from "../../components/ui/Alert";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

interface ProfileSecurityProps {
  initialEvents?: SecurityEventItem[];
}

export const ProfileSecurity: React.FC<ProfileSecurityProps> = ({
  initialEvents,
}) => {
  const { session, logout, logoutAll, clearLocalSession } = useAuth();

  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [isChangingPassword, setIsChangingPassword] = useState(false);
  const [passwordError, setPasswordError] = useState<string | null>(null);
  const [passwordSuccess, setPasswordSuccess] = useState<string | null>(null);

  const [isSigningOutAll, setIsSigningOutAll] = useState(false);
  const [sessionError, setSessionError] = useState<string | null>(null);

  const [events, setEvents] = useState<SecurityEventItem[]>(initialEvents ?? []);
  const [isLoadingEvents, setIsLoadingEvents] = useState(initialEvents === undefined);
  const [eventsError, setEventsError] = useState<string | null>(null);

  const loadEvents = useCallback(async () => {
    setIsLoadingEvents(true);
    setEventsError(null);
    try {
      const items = await getOwnSecurityEvents();
      setEvents(items);
    } catch (err) {
      setEventsError(formatApiError(err, "Could not load recent security activity."));
    } finally {
      setIsLoadingEvents(false);
    }
  }, []);

  useEffect(() => {
    if (initialEvents !== undefined) return;
    void loadEvents();
  }, [initialEvents, loadEvents]);

  const handleChangePassword = async (e: React.FormEvent) => {
    e.preventDefault();
    setPasswordError(null);
    setPasswordSuccess(null);

    if (!currentPassword) {
      setPasswordError("Please enter your current password.");
      return;
    }

    const pwError = validateNewPasswordClient(
      newPassword,
      confirmPassword,
      session?.username
    );
    if (pwError) {
      setPasswordError(pwError);
      return;
    }

    if (currentPassword === newPassword) {
      setPasswordError("New password must differ from your current password.");
      return;
    }

    setIsChangingPassword(true);
    try {
      await changeOwnPassword({ currentPassword, newPassword });
      setCurrentPassword("");
      setNewPassword("");
      setConfirmPassword("");
      setPasswordSuccess("Password updated. Signing out all sessions so you can sign in again.");
      if (clearLocalSession) {
        clearLocalSession();
      } else {
        await logout();
      }
    } catch (err) {
      const outcome = classifyPasswordAuthError(err, {
        wrongPasswordMessage: "Current password is incorrect.",
        fallbackMessage: "Password could not be updated.",
        networkErrorMessage: "Unable to reach the server. Please try again.",
      });
      if (outcome.kind === "session_expired") {
        clearLocalSession?.();
        return;
      }
      setPasswordError(outcome.message);
    } finally {
      setIsChangingPassword(false);
    }
  };

  const handleLogoutAll = async () => {
    setSessionError(null);
    setIsSigningOutAll(true);
    try {
      if (logoutAll) {
        await logoutAll();
      } else {
        await logout();
      }
    } catch (err) {
      setSessionError(formatApiError(err, "Could not sign out all sessions."));
    } finally {
      setIsSigningOutAll(false);
    }
  };

  return (
    <div className="w-full space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2">
        <div>
          <h1 className="text-xl font-bold text-text-primary">My Account &amp; Security</h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Review your account details, change your password, and manage active sessions.
          </p>
        </div>
      </div>

      {/* Account Metadata */}
      <section
        aria-labelledby="account-metadata-heading"
        className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-4"
      >
        <h2
          id="account-metadata-heading"
          className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2"
        >
          <UserCheck className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Account Details</span>
        </h2>

        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4 text-xs">
          <div>
            <span className="block text-3xs text-text-secondary">Username</span>
            <span className="font-mono font-semibold text-text-primary">
              {session?.username || session?.id || "—"}
            </span>
          </div>
          <div>
            <span className="block text-3xs text-text-secondary">Display Name</span>
            <span className="font-medium text-text-primary">
              {session?.displayName || "—"}
            </span>
          </div>
          <div>
            <span className="block text-3xs text-text-secondary">Department</span>
            <span className="font-medium text-text-primary">
              {session?.department || "—"}
            </span>
          </div>
          <div>
            <span className="block text-3xs text-text-secondary">Access Category</span>
            <span className="font-medium text-text-primary">
              {session?.accessCategory || "Employee"}
            </span>
          </div>
          <div>
            <span className="block text-3xs text-text-secondary">Access Expiry</span>
            <span className="font-medium text-text-primary">
              {session?.accessExpiresAt
                ? new Date(session.accessExpiresAt).toLocaleString()
                : "No scheduled expiry"}
            </span>
          </div>
          <div>
            <span className="block text-3xs text-text-secondary">Site / Supported Organization</span>
            <span className="font-medium text-text-primary">
              {[session?.site, session?.supportedOrganization].filter(Boolean).join(" · ") || "—"}
            </span>
          </div>
        </div>

        <div className="pt-2 border-t border-border-default">
          <span className="block text-3xs text-text-secondary mb-1.5">Assigned Roles</span>
          <div className="flex flex-wrap gap-1.5">
            {session?.roles && session.roles.length > 0 ? (
              session.roles.map((role) => (
                <Badge
                  key={role}
                  variant={role === "AccountAdmin" ? "gold" : "info"}
                >
                  {role}
                </Badge>
              ))
            ) : (
              <Badge variant="neutral">Requester</Badge>
            )}
          </div>
        </div>
      </section>

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        {/* Change Password */}
        <section
          aria-labelledby="change-password-heading"
          className="lg:col-span-7 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4"
        >
          <h2
            id="change-password-heading"
            className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2"
          >
            <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Change Password</span>
          </h2>

          <p className="text-xs text-text-secondary">
            Changing your password immediately signs out all active sessions across web, desktop,
            and mobile clients. You will be prompted to sign in again with your new password.
          </p>

          {passwordError && <Alert type="error">{passwordError}</Alert>}
          {passwordSuccess && <Alert type="success">{passwordSuccess}</Alert>}

          <form onSubmit={handleChangePassword} className="space-y-4">
            <PasswordInput
              id="account-current-password"
              label="Current Password"
              value={currentPassword}
              onChange={setCurrentPassword}
              autoComplete="current-password"
              placeholder="Enter your current password"
              disabled={isChangingPassword}
            />

            <PasswordInput
              id="account-new-password"
              label="New Password"
              value={newPassword}
              onChange={setNewPassword}
              autoComplete="new-password"
              minLength={PASSWORD_MIN_LENGTH}
              placeholder="At least 15 characters"
              disabled={isChangingPassword}
              helperText={`Minimum ${PASSWORD_MIN_LENGTH} characters (NIST SP 800-63B-4). Passphrases with spaces are encouraged; no forced complexity rules. (${newPassword.length}/${PASSWORD_MIN_LENGTH})`}
            />

            <PasswordInput
              id="account-confirm-password"
              label="Confirm New Password"
              value={confirmPassword}
              onChange={setConfirmPassword}
              autoComplete="new-password"
              minLength={PASSWORD_MIN_LENGTH}
              placeholder="Re-enter your new password"
              disabled={isChangingPassword}
            />

            <div className="flex justify-end">
              <Button
                type="submit"
                variant="primary"
                isLoading={isChangingPassword}
                className="gap-1.5"
              >
                <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
                <span>Update Password</span>
              </Button>
            </div>
          </form>
        </section>

        {/* Sign Out All Sessions */}
        <section
          aria-labelledby="sessions-heading"
          className="lg:col-span-5 rounded-xl border border-border-default bg-surface-pure p-5 space-y-4"
        >
          <h2
            id="sessions-heading"
            className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2"
          >
            <Shield className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Active Sessions</span>
          </h2>

          <p className="text-xs text-text-secondary leading-relaxed">
            If you signed in on a shared workstation or lost a device, sign out every active session
            across Web, Desktop Workbench, and Mobile immediately.
          </p>

          {sessionError && <Alert type="error">{sessionError}</Alert>}

          <Button
            type="button"
            variant="danger"
            onClick={handleLogoutAll}
            isLoading={isSigningOutAll}
            className="w-full gap-1.5"
          >
            <LogOut className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Sign Out All Sessions</span>
          </Button>
        </section>
      </div>

      {/* Recent Security Activity */}
      <section
        aria-labelledby="security-activity-heading"
        className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3"
      >
        <div className="flex items-center justify-between border-b border-border-default pb-2">
          <h2
            id="security-activity-heading"
            className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5"
          >
            <Activity className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Recent Security Activity</span>
          </h2>
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={() => void loadEvents()}
            disabled={isLoadingEvents}
            aria-label="Refresh security activity"
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
        </div>

        {eventsError && <Alert type="error">{eventsError}</Alert>}

        {isLoadingEvents ? (
          <p className="text-xs text-text-secondary py-4">Loading recent security activity...</p>
        ) : events.length === 0 ? (
          <p className="text-xs text-text-secondary py-2">No recent security events recorded.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-xs">
              <thead>
                <tr className="border-b border-border-default text-3xs uppercase text-text-secondary">
                  <th className="py-2 pr-3">When</th>
                  <th className="py-2 pr-3">Event</th>
                  <th className="py-2 pr-3">Actor</th>
                  <th className="py-2 pr-3">Result</th>
                  <th className="py-2">Detail</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border-default">
                {events.map((ev) => (
                  <tr key={ev.id}>
                    <td className="py-2 pr-3 font-mono text-3xs text-text-secondary whitespace-nowrap">
                      {new Date(ev.at).toLocaleString()}
                    </td>
                    <td className="py-2 pr-3 font-medium text-text-primary">
                      {formatSecurityEventAction(ev.action)}
                    </td>
                    <td className="py-2 pr-3 text-3xs text-text-secondary whitespace-nowrap">
                      {formatSecurityEventActor(ev)}
                    </td>
                    <td className="py-2 pr-3">
                      <Badge variant={ev.result === "succeeded" ? "success" : "warning"}>
                        {ev.result}
                      </Badge>
                    </td>
                    <td className="py-2 text-3xs text-text-secondary">
                      {ev.detail || "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
};
