import React from "react";
import {
  KeyRound,
  LogOut,
  Save,
  Shield,
  ShieldCheck,
  Unlock,
  UserCheck,
  UserX,
} from "lucide-react";
import { ACCESS_CATEGORIES, ORDINARY_ROLES } from "../../lib/accounts-api";
import { AccessCategory, AccountSummary, OrdinaryRole } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import {
  PasswordResetVerificationBox,
  PasswordResetVerificationState,
} from "./AccountDetailSections";

export interface ProfileEditorProps {
  displayName: string;
  department: string;
  supportedOrganization: string;
  site: string;
  accessCategory: string;
  accessExpiresLocal: string;
  clearAccessExpiry: boolean;
  isOperatorManaged: boolean;
  busyAction: string | null;
  onDisplayNameChange: (v: string) => void;
  onDepartmentChange: (v: string) => void;
  onSupportedOrgChange: (v: string) => void;
  onSiteChange: (v: string) => void;
  onAccessCategoryChange: (v: AccessCategory) => void;
  onAccessExpiresChange: (v: string) => void;
  onClearAccessExpiryChange: (v: boolean) => void;
  onSubmit: (e: React.FormEvent) => void;
}

export const AccountProfileEditorCard: React.FC<ProfileEditorProps> = ({
  displayName,
  department,
  supportedOrganization,
  site,
  accessCategory,
  accessExpiresLocal,
  clearAccessExpiry,
  isOperatorManaged,
  busyAction,
  onDisplayNameChange,
  onDepartmentChange,
  onSupportedOrgChange,
  onSiteChange,
  onAccessCategoryChange,
  onAccessExpiresChange,
  onClearAccessExpiryChange,
  onSubmit,
}) => (
  <form
    onSubmit={onSubmit}
    className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-4"
  >
    <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
      <UserCheck className="h-3.5 w-3.5" aria-hidden="true" />
      <span>Profile Metadata</span>
    </h2>

    <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
      <div>
        <label htmlFor="edit-display-name" className="block text-3xs font-semibold text-text-primary mb-1">
          Display Name
        </label>
        <input
          id="edit-display-name"
          type="text"
          maxLength={120}
          value={displayName}
          onChange={(e) => onDisplayNameChange(e.target.value)}
          disabled={isOperatorManaged || busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>
      <div>
        <label htmlFor="edit-department" className="block text-3xs font-semibold text-text-primary mb-1">
          Department
        </label>
        <input
          id="edit-department"
          type="text"
          maxLength={120}
          value={department}
          onChange={(e) => onDepartmentChange(e.target.value)}
          disabled={isOperatorManaged || busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>
      <div>
        <label htmlFor="edit-supported-org" className="block text-3xs font-semibold text-text-primary mb-1">
          Supported Organization
        </label>
        <input
          id="edit-supported-org"
          type="text"
          maxLength={120}
          value={supportedOrganization}
          onChange={(e) => onSupportedOrgChange(e.target.value)}
          disabled={isOperatorManaged || busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>
      <div>
        <label htmlFor="edit-site" className="block text-3xs font-semibold text-text-primary mb-1">
          Site
        </label>
        <input
          id="edit-site"
          type="text"
          maxLength={120}
          value={site}
          onChange={(e) => onSiteChange(e.target.value)}
          disabled={isOperatorManaged || busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>
      <div>
        <label htmlFor="edit-access-category" className="block text-3xs font-semibold text-text-primary mb-1">
          Access Category
        </label>
        <select
          id="edit-access-category"
          value={accessCategory}
          onChange={(e) => onAccessCategoryChange(e.target.value as AccessCategory)}
          disabled={isOperatorManaged || busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        >
          {ACCESS_CATEGORIES.map((cat) => (
            <option key={cat} value={cat}>
              {cat}
            </option>
          ))}
        </select>
      </div>
      <div>
        <label htmlFor="edit-access-expires" className="block text-3xs font-semibold text-text-primary mb-1">
          Access Expiry
        </label>
        <input
          id="edit-access-expires"
          type="datetime-local"
          value={clearAccessExpiry ? "" : accessExpiresLocal}
          onChange={(e) => {
            onClearAccessExpiryChange(false);
            onAccessExpiresChange(e.target.value);
          }}
          disabled={isOperatorManaged || busyAction !== null || clearAccessExpiry}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>
    </div>

    {!isOperatorManaged && (
      <div className="flex flex-wrap items-center justify-between gap-2 pt-1">
        <label className="inline-flex items-center gap-2 text-xs text-text-secondary cursor-pointer">
          <input
            type="checkbox"
            checked={clearAccessExpiry}
            onChange={(e) => onClearAccessExpiryChange(e.target.checked)}
            disabled={busyAction !== null}
          />
          <span>Remove scheduled expiry</span>
        </label>
        <Button
          type="submit"
          variant="primary"
          size="sm"
          isLoading={busyAction === "profile"}
          disabled={busyAction !== null && busyAction !== "profile"}
          className="gap-1.5"
        >
          <Save className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Save Profile</span>
        </Button>
      </div>
    )}
  </form>
);

export const AccountRolesEditorCard: React.FC<{
  accountRoles: string[];
  selectedRoles: OrdinaryRole[];
  isOperatorManaged: boolean;
  busyAction: string | null;
  onToggleRole: (role: OrdinaryRole) => void;
  onSubmit: (e: React.FormEvent) => void;
}> = ({
  accountRoles,
  selectedRoles,
  isOperatorManaged,
  busyAction,
  onToggleRole,
  onSubmit,
}) => (
  <form
    onSubmit={onSubmit}
    className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3"
  >
    <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
      <Shield className="h-3.5 w-3.5" aria-hidden="true" />
      <span>Assigned Roles</span>
    </h2>

    {isOperatorManaged ? (
      <div className="flex flex-wrap gap-1.5">
        {accountRoles.map((r) => (
          <Badge key={r} variant={r === "AccountAdmin" ? "gold" : "info"}>
            {r}
          </Badge>
        ))}
      </div>
    ) : (
      <>
        <div className="grid grid-cols-2 sm:grid-cols-3 gap-2">
          {ORDINARY_ROLES.map((role) => (
            <label
              key={role}
              className="flex items-center gap-2 rounded-md border border-border-default bg-canvas px-2.5 py-2 text-xs text-text-primary cursor-pointer"
            >
              <input
                type="checkbox"
                checked={selectedRoles.includes(role)}
                onChange={() => onToggleRole(role)}
                disabled={busyAction !== null}
              />
              <span>{role}</span>
            </label>
          ))}
        </div>
        <div className="flex flex-wrap items-center justify-between gap-2 pt-1">
          <p className="text-3xs text-text-secondary">
            Changing roles revokes active sessions and outstanding recovery codes immediately. AccountAdmin cannot be granted
            here.
          </p>
          <Button
            type="submit"
            variant="outline"
            size="sm"
            isLoading={busyAction === "roles"}
            disabled={busyAction !== null && busyAction !== "roles"}
          >
            Update Roles
          </Button>
        </div>
      </>
    )}
  </form>
);

export const AccountLifecycleControls: React.FC<{
  account: AccountSummary;
  expired: boolean;
  busyAction: string | null;
  lifecycleReason: string;
  reactivateExpiresLocal: string;
  clearExpiryOnReactivate: boolean;
  resetVerification: PasswordResetVerificationState;
  onResetVerificationChange: (next: PasswordResetVerificationState) => void;
  onLifecycleReasonChange: (v: string) => void;
  onReactivateExpiresChange: (v: string) => void;
  onClearExpiryOnReactivateChange: (v: boolean) => void;
  onIssueCode: (purpose: "activation" | "password_reset") => void;
  onUnlock: () => void;
  onRevokeSessions: () => void;
  onDisable: () => void;
  onReactivate: () => void;
}> = ({
  account,
  expired,
  busyAction,
  lifecycleReason,
  reactivateExpiresLocal,
  clearExpiryOnReactivate,
  resetVerification,
  onResetVerificationChange,
  onLifecycleReasonChange,
  onReactivateExpiresChange,
  onClearExpiryOnReactivateChange,
  onIssueCode,
  onUnlock,
  onRevokeSessions,
  onDisable,
  onReactivate,
}) => (
  <>
    <section className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
        <span>Recovery &amp; Session Controls</span>
      </h2>

      <p className="text-3xs text-text-secondary leading-relaxed">
        Verify the employee&apos;s identity via an approved Goldtech workplace channel before
        issuing any one-time code.
      </p>

      <div className="flex flex-col gap-2">
        {account.pendingActivation && account.enabled && !expired && (
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={() => onIssueCode("activation")}
            isLoading={busyAction === "activation"}
            disabled={busyAction !== null && busyAction !== "activation"}
            className="justify-start gap-2"
          >
            <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Reissue Activation Code</span>
          </Button>
        )}

        {!account.pendingActivation && account.enabled && !expired && (
          <PasswordResetVerificationBox
            state={resetVerification}
            busyAction={busyAction}
            onChange={onResetVerificationChange}
            onIssue={() => onIssueCode("password_reset")}
          />
        )}

        {account.isLockedOut && (
          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={onUnlock}
            isLoading={busyAction === "unlock"}
            disabled={busyAction !== null && busyAction !== "unlock"}
            className="justify-start gap-2"
          >
            <Unlock className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Unlock Account</span>
          </Button>
        )}

        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={onRevokeSessions}
          isLoading={busyAction === "revoke"}
          disabled={busyAction !== null && busyAction !== "revoke"}
          className="justify-start gap-2"
        >
          <LogOut className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Revoke Active Sessions</span>
        </Button>
      </div>
    </section>

    <section className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        {account.enabled ? (
          <UserX className="h-3.5 w-3.5 text-status-danger" aria-hidden="true" />
        ) : (
          <ShieldCheck className="h-3.5 w-3.5 text-status-success" aria-hidden="true" />
        )}
        <span>{account.enabled ? "Disable Account" : "Reactivate Account"}</span>
      </h2>

      <div>
        <label htmlFor="lifecycle-reason" className="block text-3xs font-semibold text-text-primary mb-1">
          Reason (Optional, max 180 characters)
        </label>
        <input
          id="lifecycle-reason"
          type="text"
          maxLength={180}
          placeholder={
            account.enabled
              ? "e.g. Internship completed or separation"
              : "e.g. Approved return from leave"
          }
          value={lifecycleReason}
          onChange={(e) => onLifecycleReasonChange(e.target.value)}
          disabled={busyAction !== null}
          className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
        />
      </div>

      {account.enabled ? (
        <Button
          type="button"
          variant="danger"
          size="sm"
          onClick={onDisable}
          isLoading={busyAction === "disable"}
          disabled={busyAction !== null && busyAction !== "disable"}
          className="w-full gap-1.5"
        >
          <UserX className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Disable Account Immediately</span>
        </Button>
      ) : (
        <div className="space-y-3">
          <div>
            <label htmlFor="reactivate-expires" className="block text-3xs font-semibold text-text-primary mb-1">
              Updated Access Expiry (Optional)
            </label>
            <input
              id="reactivate-expires"
              type="datetime-local"
              value={clearExpiryOnReactivate ? "" : reactivateExpiresLocal}
              onChange={(e) => {
                onClearExpiryOnReactivateChange(false);
                onReactivateExpiresChange(e.target.value);
              }}
              disabled={busyAction !== null || clearExpiryOnReactivate}
              className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
          <label className="inline-flex items-center gap-2 text-xs text-text-secondary cursor-pointer">
            <input
              type="checkbox"
              checked={clearExpiryOnReactivate}
              onChange={(e) => onClearExpiryOnReactivateChange(e.target.checked)}
              disabled={busyAction !== null}
            />
            <span>Clear existing expiry on reactivation</span>
          </label>
          <Button
            type="button"
            variant="primary"
            size="sm"
            onClick={onReactivate}
            isLoading={busyAction === "reactivate"}
            disabled={busyAction !== null && busyAction !== "reactivate"}
            className="w-full gap-1.5"
          >
            <ShieldCheck className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Reactivate Account</span>
          </Button>
        </div>
      )}
    </section>
  </>
);
