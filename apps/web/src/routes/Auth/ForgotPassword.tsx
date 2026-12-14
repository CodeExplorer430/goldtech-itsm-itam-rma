import React from "react";
import { Link } from "react-router-dom";
import { ArrowLeft, KeyRound, ShieldCheck, UserPlus } from "lucide-react";
import { AuthPageShell } from "../../components/auth/AuthPageShell";
import { Alert } from "../../components/ui/Alert";
import { buttonVariants } from "../../components/ui/Button";

export const ForgotPassword: React.FC = () => {
  return (
    <AuthPageShell
      title="Forgot Password"
      subtitle="Administrator-assisted workplace password recovery"
    >
      <div className="space-y-4">
        <Alert type="info" title="How password recovery works">
          Goldtech does not send automated password reset emails or SMS links. Password resets use a
          single-use code issued in person or through approved workplace channels after identity
          verification.
        </Alert>

        <ol className="space-y-2.5 rounded-xl border border-border-default bg-canvas p-4 text-xs text-text-primary list-decimal list-inside">
          <li>
            Contact an authorized <strong>Account Administrator</strong> (such as the Business Unit
            Head or delegated IT administrator) through your normal Goldtech workplace channel.
          </li>
          <li>
            Complete workplace identity verification so the administrator can issue a{" "}
            <strong>one-time reset code</strong> (valid for a short window, typically 20 minutes).
          </li>
          <li>
            Select <strong>I have a reset code</strong> below to enter your username, one-time code,
            and a new 15+ character passphrase.
          </li>
        </ol>

        <div className="rounded-lg border border-border-default bg-surface-secondary/60 px-3.5 py-2.5 text-3xs text-text-secondary flex items-start gap-2">
          <ShieldCheck className="h-4 w-4 text-brand-primary shrink-0 mt-0.5" aria-hidden="true" />
          <span>
            Each reset code can only be used once and cannot reactivate disabled or expired
            accounts. After resetting your password, you will sign in again with your new password.
          </span>
        </div>

        <div className="space-y-2.5 pt-1">
          <Link
            to="/reset-password"
            className={buttonVariants({
              variant: "primary",
              size: "lg",
              className: "w-full gap-2",
            })}
          >
            <KeyRound className="h-4 w-4" aria-hidden="true" />
            <span>I have a reset code</span>
          </Link>

          <Link
            to="/activate"
            className={buttonVariants({
              variant: "outline",
              size: "md",
              className: "w-full gap-2",
            })}
          >
            <UserPlus className="h-4 w-4" aria-hidden="true" />
            <span>Activate a new account</span>
          </Link>
        </div>

        <div className="pt-3 border-t border-border-default text-center">
          <Link
            to="/"
            className="inline-flex items-center gap-1.5 text-xs font-medium text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
          >
            <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Back to Sign In</span>
          </Link>
        </div>
      </div>
    </AuthPageShell>
  );
};
