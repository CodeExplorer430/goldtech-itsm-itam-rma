import React, { useState } from "react";
import { Link } from "react-router-dom";
import { ArrowLeft, KeyRound, LogIn, User, UserCheck } from "lucide-react";
import { AuthPageShell } from "../../components/auth/AuthPageShell";
import { PasswordInput } from "../../components/auth/PasswordInput";
import { Alert } from "../../components/ui/Alert";
import { Button, buttonVariants } from "../../components/ui/Button";
import { useAuth } from "../../lib/auth-context";
import {
  PASSWORD_MIN_LENGTH,
  formatRedeemError,
  redeemAccountActivation,
  validateNewPasswordClient,
} from "../../lib/accounts-api";

export const ActivateAccount: React.FC = () => {
  const { session, isAuthenticated, clearLocalSession } = useAuth();
  const [username, setUsername] = useState("");
  const [code, setCode] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [succeeded, setSucceeded] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);

    const trimmedUser = username.trim();
    const trimmedCode = code.trim();
    if (!trimmedUser) {
      setErrorMsg("Please enter your assigned username.");
      return;
    }
    if (!trimmedCode) {
      setErrorMsg("Please paste or enter your one-time activation code.");
      return;
    }

    const pwError = validateNewPasswordClient(newPassword, confirmPassword, trimmedUser);
    if (pwError) {
      setErrorMsg(pwError);
      return;
    }

    setIsSubmitting(true);
    try {
      await redeemAccountActivation({
        username: trimmedUser,
        code: trimmedCode,
        newPassword,
      });
      if (isAuthenticated || session) {
        clearLocalSession?.();
      }
      setCode("");
      setNewPassword("");
      setConfirmPassword("");
      setSucceeded(true);
    } catch (err) {
      setErrorMsg(formatRedeemError(err, "activate"));
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <AuthPageShell
      title="Activate Account"
      subtitle="Set your initial password with an administrator activation code"
    >
      {succeeded ? (
        <div className="space-y-4">
          <Alert type="success" title="Account activated">
            Your Goldtech account is now active. Sign in using your username and the password you
            just created.
          </Alert>
          <Link
            to="/"
            className={buttonVariants({
              variant: "primary",
              size: "lg",
              className: "w-full gap-2",
            })}
          >
            <LogIn className="h-4 w-4" aria-hidden="true" />
            <span>Continue to Sign In</span>
          </Link>
        </div>
      ) : (
        <form onSubmit={handleSubmit} className="space-y-4">
          {errorMsg && (
            <Alert type="error">{errorMsg}</Alert>
          )}

          <div>
            <label htmlFor="activate-username" className="block text-xs font-semibold text-text-primary mb-1">
              Username <span className="text-status-danger">*</span>
            </label>
            <div className="relative">
              <User
                className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-text-secondary"
                aria-hidden="true"
              />
              <input
                id="activate-username"
                type="text"
                required
                autoComplete="username"
                placeholder="Enter your assigned username"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                disabled={isSubmitting}
                className="w-full rounded-lg border border-border-default bg-canvas pl-9 pr-3 py-2 text-sm text-text-primary placeholder:text-text-secondary/70 transition-[border-color,box-shadow] duration-150 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>

          <div>
            <label htmlFor="activate-code" className="block text-xs font-semibold text-text-primary mb-1">
              One-Time Activation Code <span className="text-status-danger">*</span>
            </label>
            <div className="relative">
              <KeyRound
                className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-text-secondary"
                aria-hidden="true"
              />
              <input
                id="activate-code"
                type="text"
                required
                autoComplete="one-time-code"
                spellCheck={false}
                placeholder="Paste the one-time activation code"
                value={code}
                onChange={(e) => setCode(e.target.value)}
                disabled={isSubmitting}
                className="w-full rounded-lg border border-border-default bg-canvas pl-9 pr-3 py-2 font-mono text-sm text-text-primary placeholder:text-text-secondary/70 placeholder:font-sans transition-[border-color,box-shadow] duration-150 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>

          <PasswordInput
            id="activate-new-password"
            label="New Password"
            value={newPassword}
            onChange={setNewPassword}
            autoComplete="new-password"
            minLength={PASSWORD_MIN_LENGTH}
            placeholder="At least 15 characters"
            disabled={isSubmitting}
            helperText={`Minimum ${PASSWORD_MIN_LENGTH} characters (NIST SP 800-63B-4). Passphrases with spaces are encouraged; pasting from a password manager is supported. (${newPassword.length}/${PASSWORD_MIN_LENGTH})`}
          />

          <PasswordInput
            id="activate-confirm-password"
            label="Confirm New Password"
            value={confirmPassword}
            onChange={setConfirmPassword}
            autoComplete="new-password"
            minLength={PASSWORD_MIN_LENGTH}
            placeholder="Re-enter your new password"
            disabled={isSubmitting}
          />

          <Button
            type="submit"
            variant="primary"
            size="lg"
            isLoading={isSubmitting}
            className="w-full gap-2"
          >
            <UserCheck className="h-4 w-4" aria-hidden="true" />
            <span>Activate Account</span>
          </Button>

          <div className="pt-3 border-t border-border-default flex items-center justify-between text-xs">
            <Link
              to="/forgot-password"
              className="text-text-secondary hover:text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
            >
              Forgot password?
            </Link>
            <Link
              to="/"
              className="inline-flex items-center gap-1 font-medium text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
            >
              <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
              <span>Back to Sign In</span>
            </Link>
          </div>
        </form>
      )}
    </AuthPageShell>
  );
};
