import React, { useState } from "react";
import { ShieldCheck } from "lucide-react";
import { Modal } from "../ui/Modal";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { PasswordInput } from "../auth/PasswordInput";
import { classifyPasswordAuthError, reauthenticateSession } from "../../lib/accounts-api";
import { useAuth } from "../../lib/auth-context";

interface ReauthModalProps {
  isOpen: boolean;
  onClose: () => void;
  onConfirmed: () => void;
  actionDescription?: string;
}

export const ReauthModal: React.FC<ReauthModalProps> = ({
  isOpen,
  onClose,
  onConfirmed,
  actionDescription,
}) => {
  const { updateReauthenticatedAt, clearLocalSession } = useAuth();
  const [currentPassword, setCurrentPassword] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleClose = () => {
    setCurrentPassword("");
    setErrorMsg(null);
    onClose();
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    if (!currentPassword) {
      setErrorMsg("Enter your current password to continue.");
      return;
    }

    setIsSubmitting(true);
    try {
      const res = await reauthenticateSession(currentPassword);
      updateReauthenticatedAt?.(res.reauthenticatedAt);
      setCurrentPassword("");
      setErrorMsg(null);
      onConfirmed();
    } catch (err) {
      const outcome = classifyPasswordAuthError(err, {
        wrongPasswordMessage:
          "Password verification failed. Check your current password and try again.",
        fallbackMessage: "Password confirmation failed.",
        networkErrorMessage: "Unable to reach the server to confirm your password.",
        rateLimitMessage:
          "Too many confirmation attempts. Please wait a moment and try again.",
      });
      if (outcome.kind === "session_expired") {
        setCurrentPassword("");
        setErrorMsg(null);
        clearLocalSession?.();
        onClose();
        return;
      }
      setErrorMsg(outcome.message);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <Modal
      isOpen={isOpen}
      onClose={handleClose}
      title="Confirm Your Password"
      description={
        actionDescription ||
        "Recent password confirmation is required for sensitive account administration actions (valid for 15 minutes)."
      }
      maxWidth="md"
    >
      <form onSubmit={handleSubmit} className="space-y-4">
        {errorMsg && <Alert type="error">{errorMsg}</Alert>}

        <PasswordInput
          id="reauth-current-password"
          label="Your Current Password"
          value={currentPassword}
          onChange={setCurrentPassword}
          autoComplete="current-password"
          placeholder="Enter your administrator password"
          disabled={isSubmitting}
        />

        <div className="flex justify-end gap-2 pt-2">
          <Button
            type="button"
            variant="outline"
            onClick={handleClose}
            disabled={isSubmitting}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            variant="primary"
            isLoading={isSubmitting}
            className="gap-1.5"
          >
            <ShieldCheck className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Confirm &amp; Continue</span>
          </Button>
        </div>
      </form>
    </Modal>
  );
};
