import React, { useState } from "react";
import { Check, Copy, KeyRound } from "lucide-react";
import { Modal } from "../ui/Modal";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";

export interface OneTimeCodeDisplay {
  purpose: "activation" | "password_reset";
  username: string;
  code: string;
  expiresAt: string;
}

interface IssuedCodeModalProps {
  issued: OneTimeCodeDisplay | null;
  onClose: () => void;
}

export const IssuedCodeModal: React.FC<IssuedCodeModalProps> = ({
  issued,
  onClose,
}) => {
  const [copied, setCopied] = useState(false);

  const handleClose = () => {
    setCopied(false);
    onClose();
  };

  if (!issued) return null;

  const isActivation = issued.purpose === "activation";
  const portalPath = isActivation ? "/activate" : "/reset-password";
  const title = isActivation
    ? "One-Time Account Activation Code"
    : "One-Time Password Reset Code";

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(issued.code);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };

  return (
    <Modal
      isOpen={true}
      onClose={handleClose}
      title={title}
      description={`Issued for ${issued.username}`}
      maxWidth="md"
    >
      <div className="space-y-4">
        <Alert type="warning" title="Shown once — copy before closing">
          This one-time code is not stored in plaintext and cannot be viewed again after you close
          this dialog. Share it directly with the verified user through an approved Goldtech
          workplace channel (never embed it in URLs or logs).
        </Alert>

        <div className="rounded-xl border border-border-default bg-canvas p-4 space-y-2.5">
          <div className="flex items-center justify-between gap-2">
            <span className="text-3xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5">
              <KeyRound className="h-3.5 w-3.5 text-brand-primary" aria-hidden="true" />
              <span>{isActivation ? "Activation Code" : "Reset Code"}</span>
            </span>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => void handleCopy()}
              className="gap-1.5"
            >
              {copied ? (
                <>
                  <Check className="h-3.5 w-3.5 text-status-success" aria-hidden="true" />
                  <span>Copied</span>
                </>
              ) : (
                <>
                  <Copy className="h-3.5 w-3.5" aria-hidden="true" />
                  <span>Copy Code</span>
                </>
              )}
            </Button>
          </div>
          <code
            data-testid="one-time-code-value"
            className="block w-full select-all rounded-lg border border-border-default bg-surface-pure px-3 py-2.5 font-mono text-sm font-semibold text-text-primary break-all"
          >
            {issued.code}
          </code>
        </div>

        <div className="rounded-lg border border-border-default bg-surface-secondary/60 p-3 text-xs space-y-1">
          <p className="text-text-primary">
            <span className="font-semibold">Username:</span>{" "}
            <span className="font-mono">{issued.username}</span>
          </p>
          <p className="text-text-primary">
            <span className="font-semibold">Expires:</span>{" "}
            <span>{new Date(issued.expiresAt).toLocaleString()}</span>
          </p>
          <p className="text-text-secondary">
            Instruct the user to open{" "}
            <span className="font-mono font-semibold text-text-primary">{portalPath}</span> in
            Goldtech Web Portal to set a 15+ character password.
          </p>
        </div>

        <div className="flex justify-end pt-1">
          <Button type="button" variant="primary" onClick={handleClose}>
            Done — Close Window
          </Button>
        </div>
      </div>
    </Modal>
  );
};
