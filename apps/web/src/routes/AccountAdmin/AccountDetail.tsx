import React, { useCallback, useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { ArrowLeft, RefreshCw, ShieldAlert } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  ORDINARY_ROLES, disableAccount, formatAccountAdminError, getAccount,
  getAccountResponsibilities, getAccountSecurityEvents, isReauthenticationRequired,
  issuePasswordResetCode, reactivateAccount, reissueActivationCode,
  revokeAccountSessions, unlockAccount, updateAccount, updateAccountRoles,
} from "../../lib/accounts-api";
import { ApiError, formatApiError, isValidUuid } from "../../lib/api-client";
import {
  AccountResponsibilities, AccountSummary, OrdinaryRole, SecurityEventItem,
} from "../../lib/types";
import { Alert } from "../../components/ui/Alert";
import { Button, buttonVariants } from "../../components/ui/Button";
import { IssuedCodeModal, OneTimeCodeDisplay } from "../../components/accounts/IssuedCodeModal";
import { ReauthModal } from "../../components/accounts/ReauthModal";
import {
  AccountResponsibilitiesCard, AccountSecurityEventsCard, AccountStatusBadges,
  PasswordResetVerificationState, isAccountExpired, toLocalDateTimeInput,
} from "./AccountDetailSections";
import {
  AccountLifecycleControls, AccountProfileEditorCard, AccountRolesEditorCard,
} from "./AccountDetailPanels";

interface AccountDetailProps {
  initialAccount?: AccountSummary;
  initialResponsibilities?: AccountResponsibilities | null;
  initialEvents?: SecurityEventItem[];
}

export const AccountDetail: React.FC<AccountDetailProps> = ({
  initialAccount,
  initialResponsibilities,
  initialEvents,
}) => {
  const { id } = useParams<{ id: string }>();
  const { session, isAccountAdmin } = useAuth();
  const targetId = initialAccount?.id ?? id;
  const hasInvalidId = !initialAccount && !isValidUuid(id);

  const [account, setAccount] = useState<AccountSummary | null>(initialAccount ?? null);
  const [accountVersion, setAccountVersion] = useState<number>(
    initialAccount?.accountVersion ?? 1
  );
  const [responsibilities, setResponsibilities] = useState<AccountResponsibilities | null>(
    initialResponsibilities ?? null
  );
  const [events, setEvents] = useState<SecurityEventItem[]>(initialEvents ?? []);
  const [eventsRestricted, setEventsRestricted] = useState(false);

  const [isLoading, setIsLoading] = useState(
    !initialAccount && !hasInvalidId && isAccountAdmin
  );
  const [loadError, setLoadError] = useState<string | null>(
    hasInvalidId ? "Invalid account identifier." : null
  );
  const [actionError, setActionError] = useState<string | null>(null);
  const [actionSuccess, setActionSuccess] = useState<string | null>(null);
  const [busyAction, setBusyAction] = useState<string | null>(null);

  const [displayName, setDisplayName] = useState(initialAccount?.displayName ?? "");
  const [department, setDepartment] = useState(initialAccount?.department ?? "");
  const [supportedOrganization, setSupportedOrganization] = useState(
    initialAccount?.supportedOrganization ?? ""
  );
  const [site, setSite] = useState(initialAccount?.site ?? "");
  const [accessCategory, setAccessCategory] = useState<string>(
    initialAccount?.accessCategory ?? "Employee"
  );
  const [accessExpiresLocal, setAccessExpiresLocal] = useState(
    toLocalDateTimeInput(initialAccount?.accessExpiresAt ?? null)
  );
  const [clearAccessExpiry, setClearAccessExpiry] = useState(false);
  const [selectedRoles, setSelectedRoles] = useState<OrdinaryRole[]>(
    (initialAccount?.roles ?? []).filter((r): r is OrdinaryRole =>
      ORDINARY_ROLES.includes(r as OrdinaryRole)
    )
  );
  const [lifecycleReason, setLifecycleReason] = useState("");
  const [reactivateExpiresLocal, setReactivateExpiresLocal] = useState("");
  const [clearExpiryOnReactivate, setClearExpiryOnReactivate] = useState(false);
  const [resetVerification, setResetVerification] = useState<PasswordResetVerificationState>({
    confirmed: false,
    channel: "WalkIn",
    reason: "",
  });

  const [issuedCode, setIssuedCode] = useState<OneTimeCodeDisplay | null>(null);
  const [reauthOpen, setReauthOpen] = useState(false);
  const pendingRetryRef = useRef<(() => Promise<void>) | null>(null);

  const syncFormFromAccount = useCallback((acc: AccountSummary, version?: number) => {
    setAccount(acc);
    setAccountVersion(version ?? acc.accountVersion);
    setDisplayName(acc.displayName ?? "");
    setDepartment(acc.department ?? "");
    setSupportedOrganization(acc.supportedOrganization ?? "");
    setSite(acc.site ?? "");
    setAccessCategory(acc.accessCategory || "Employee");
    setAccessExpiresLocal(toLocalDateTimeInput(acc.accessExpiresAt));
    setClearAccessExpiry(false);
    setSelectedRoles(
      acc.roles.filter((r): r is OrdinaryRole =>
        ORDINARY_ROLES.includes(r as OrdinaryRole)
      )
    );
  }, []);

  const loadBundle = useCallback(async () => {
    if (!isAccountAdmin || !targetId || !isValidUuid(targetId)) return;
    setIsLoading(true);
    setLoadError(null);
    setEventsRestricted(false);

    try {
      const accountRes = await getAccount(targetId);
      syncFormFromAccount(accountRes.account, accountRes.version);

      const [respResult, eventsResult] = await Promise.allSettled([
        getAccountResponsibilities(targetId),
        getAccountSecurityEvents(targetId),
      ]);

      setResponsibilities(respResult.status === "fulfilled" ? respResult.value : null);

      if (eventsResult.status === "fulfilled") {
        setEvents(eventsResult.value);
      } else if (
        eventsResult.reason instanceof ApiError &&
        eventsResult.reason.status === 403
      ) {
        setEventsRestricted(true);
        setEvents([]);
      } else {
        setEvents([]);
      }
    } catch (err) {
      setAccount(null);
      setLoadError(formatApiError(err, "Could not load account details."));
    } finally {
      setIsLoading(false);
    }
  }, [isAccountAdmin, targetId, syncFormFromAccount]);

  useEffect(() => {
    if (initialAccount !== undefined || !isAccountAdmin || hasInvalidId) return;
    void loadBundle();
  }, [initialAccount, isAccountAdmin, hasInvalidId, loadBundle]);

  if (!isAccountAdmin) {
    return (
      <div className="max-w-lg py-10 space-y-4">
        <Alert type="error" title="Account Administration Restricted">
          You need the <strong>AccountAdmin</strong> role to view or manage user accounts.
        </Alert>
        <Link to="/" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Return to Support Requests
        </Link>
      </div>
    );
  }

  const runAdminMutation = async (actionKey: string, executor: () => Promise<void>) => {
    setActionError(null);
    setActionSuccess(null);
    setBusyAction(actionKey);
    try {
      await executor();
    } catch (err) {
      if (isReauthenticationRequired(err)) {
        pendingRetryRef.current = () => runAdminMutation(actionKey, executor);
        setReauthOpen(true);
        return;
      }
      setActionError(formatAccountAdminError(err, "Administrative action failed."));
    } finally {
      setBusyAction(null);
    }
  };

  if (isLoading && !account) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading account...</p>
      </div>
    );
  }

  if (!account) {
    return (
      <div className="max-w-md py-12 space-y-3">
        <ShieldAlert className="h-9 w-9 text-status-danger" aria-hidden="true" />
        <h1 className="text-base font-bold text-text-primary">Account Not Found</h1>
        <p className="text-xs text-text-secondary">
          {loadError || "The requested account could not be loaded."}
        </p>
        <Link to="/accounts" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Back to Accounts
        </Link>
      </div>
    );
  }

  const isSelfTarget = session?.id === account.id;
  const isOperatorManaged =
    account.isProtected || account.roles.includes("AccountAdmin") || isSelfTarget;
  const expired = isAccountExpired(account);

  const handleSaveProfile = (e: React.FormEvent) => {
    e.preventDefault();
    void runAdminMutation("profile", async () => {
      let parsedExpires: string | null = null;
      if (!clearAccessExpiry && accessExpiresLocal.trim()) {
        const dt = new Date(accessExpiresLocal);
        if (Number.isNaN(dt.getTime())) {
          setActionError("Enter a valid access expiry date and time.");
          return;
        }
        parsedExpires = dt.toISOString();
      }
      const res = await updateAccount(account.id, accountVersion, {
        displayName: displayName.trim(),
        department: department.trim(),
        supportedOrganization: supportedOrganization.trim(),
        site: site.trim(),
        accessCategory,
        accessExpiresAt: clearAccessExpiry ? null : parsedExpires,
        clearAccessExpiresAt: clearAccessExpiry,
      });
      syncFormFromAccount(res.data, res.version ?? res.data.accountVersion);
      setActionSuccess("Account profile updated.");
      await loadBundle();
    });
  };

  const handleSaveRoles = (e: React.FormEvent) => {
    e.preventDefault();
    if (selectedRoles.length === 0) {
      setActionError("At least one ordinary role is required.");
      return;
    }
    void runAdminMutation("roles", async () => {
      const res = await updateAccountRoles(account.id, accountVersion, selectedRoles);
      syncFormFromAccount(res.data, res.version ?? res.data.accountVersion);
      setActionSuccess("Account roles updated.");
      await loadBundle();
    });
  };

  const handleIssueCode = (purpose: "activation" | "password_reset") => {
    if (purpose === "password_reset" && !resetVerification.confirmed) {
      setActionError(
        "Confirm that you verified this employee's identity through an approved workplace channel before issuing a password reset code."
      );
      return;
    }
    const resetPayload =
      purpose === "password_reset"
        ? {
            verificationConfirmed: true as const,
            verificationChannel: resetVerification.channel,
            reason: resetVerification.reason.trim() || undefined,
          }
        : null;
    void runAdminMutation(purpose, async () => {
      const res =
        purpose === "activation"
          ? await reissueActivationCode(account.id, accountVersion)
          : await issuePasswordResetCode(account.id, accountVersion, resetPayload!);
      if (res.version) setAccountVersion(res.version);
      if (purpose === "password_reset") {
        setResetVerification((prev) => ({ ...prev, confirmed: false, reason: "" }));
      }
      setIssuedCode({
        purpose,
        username: account.username,
        code: res.data.code,
        expiresAt: res.data.expiresAt,
      });
      setActionSuccess(
        purpose === "activation"
          ? "One-time activation code issued."
          : "One-time password reset code issued."
      );
      await loadBundle();
    });
  };

  const handleUnlock = () =>
    void runAdminMutation("unlock", async () => {
      const res = await unlockAccount(account.id, accountVersion);
      syncFormFromAccount(res.data, res.version ?? res.data.accountVersion);
      setActionSuccess("Account lockout cleared.");
      await loadBundle();
    });

  const handleRevokeSessions = () =>
    void runAdminMutation("revoke", async () => {
      const res = await revokeAccountSessions(account.id, accountVersion);
      if (res.version) setAccountVersion(res.version);
      setActionSuccess("All active sessions revoked for this account.");
      await loadBundle();
    });

  const handleDisable = () =>
    void runAdminMutation("disable", async () => {
      const res = await disableAccount(account.id, accountVersion, lifecycleReason);
      syncFormFromAccount(res.data.account, res.version ?? res.data.account.accountVersion);
      setResponsibilities(res.data.outstandingResponsibilities);
      setLifecycleReason("");
      setActionSuccess("Account disabled and all active sessions and recovery codes revoked.");
      await loadBundle();
    });

  const handleReactivate = () =>
    void runAdminMutation("reactivate", async () => {
      let nextExpiry: string | null = null;
      if (!clearExpiryOnReactivate && reactivateExpiresLocal.trim()) {
        const dt = new Date(reactivateExpiresLocal);
        if (Number.isNaN(dt.getTime()) || dt.getTime() <= Date.now()) {
          setActionError("New access expiry must be in the future.");
          return;
        }
        nextExpiry = dt.toISOString();
      }
      const res = await reactivateAccount(account.id, accountVersion, {
        reason: lifecycleReason.trim() || null,
        accessExpiresAt: clearExpiryOnReactivate ? null : nextExpiry,
        clearAccessExpiresAt: clearExpiryOnReactivate,
      });
      syncFormFromAccount(res.data, res.version ?? res.data.accountVersion);
      setLifecycleReason("");
      setReactivateExpiresLocal("");
      setClearExpiryOnReactivate(false);
      setActionSuccess("Account reactivated.");
      await loadBundle();
    });

  return (
    <div className="w-full space-y-5">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3">
          <Link
            to="/accounts"
            aria-label="Back to Account Administration"
            className="text-text-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-focus-ring rounded p-0.5"
          >
            <ArrowLeft className="h-4 w-4" aria-hidden="true" />
          </Link>
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h1 className="text-lg font-bold text-text-primary">
                {account.displayName || account.username}
              </h1>
              <AccountStatusBadges account={account} />
              <span className="font-mono text-3xs text-text-secondary tabular-nums">
                v{accountVersion}
              </span>
            </div>
            <p className="font-mono text-xs text-text-secondary">{account.username}</p>
          </div>
        </div>

        <Button
          type="button"
          variant="ghost"
          size="sm"
          onClick={() => void loadBundle()}
          aria-label="Refresh account details"
        >
          <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
        </Button>
      </div>

      {isOperatorManaged && (
        <Alert type="warning" title="Operator-Managed Account (Read-Only)">
          {isSelfTarget
            ? "You cannot modify your own roles, status, or recovery credentials here. Use My Account for self-service password changes or the operator channel for administrative changes."
            : "Protected accounts and AccountAdmin accounts cannot be modified, reset, or disabled through the web UI. Use the authorized operator CLI channel."}
        </Alert>
      )}

      {actionError && <Alert type="error">{actionError}</Alert>}
      {actionSuccess && <Alert type="success">{actionSuccess}</Alert>}

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <div className="lg:col-span-7 space-y-5">
          <AccountProfileEditorCard
            displayName={displayName}
            department={department}
            supportedOrganization={supportedOrganization}
            site={site}
            accessCategory={accessCategory}
            accessExpiresLocal={accessExpiresLocal}
            clearAccessExpiry={clearAccessExpiry}
            isOperatorManaged={isOperatorManaged}
            busyAction={busyAction}
            onDisplayNameChange={setDisplayName}
            onDepartmentChange={setDepartment}
            onSupportedOrgChange={setSupportedOrganization}
            onSiteChange={setSite}
            onAccessCategoryChange={setAccessCategory}
            onAccessExpiresChange={setAccessExpiresLocal}
            onClearAccessExpiryChange={setClearAccessExpiry}
            onSubmit={handleSaveProfile}
          />

          <AccountRolesEditorCard
            accountRoles={account.roles}
            selectedRoles={selectedRoles}
            isOperatorManaged={isOperatorManaged}
            busyAction={busyAction}
            onToggleRole={(role) =>
              setSelectedRoles((prev) =>
                prev.includes(role) ? prev.filter((item) => item !== role) : [...prev, role]
              )
            }
            onSubmit={handleSaveRoles}
          />

          <AccountSecurityEventsCard
            events={events}
            restricted={eventsRestricted}
            isLoading={isLoading}
          />
        </div>

        <div className="lg:col-span-5 space-y-5">
          <AccountResponsibilitiesCard
            responsibilities={responsibilities}
            isLoading={isLoading}
          />

          {!isOperatorManaged && (
            <AccountLifecycleControls
              account={account}
              expired={expired}
              busyAction={busyAction}
              lifecycleReason={lifecycleReason}
              reactivateExpiresLocal={reactivateExpiresLocal}
              clearExpiryOnReactivate={clearExpiryOnReactivate}
              resetVerification={resetVerification}
              onResetVerificationChange={setResetVerification}
              onLifecycleReasonChange={setLifecycleReason}
              onReactivateExpiresChange={setReactivateExpiresLocal}
              onClearExpiryOnReactivateChange={setClearExpiryOnReactivate}
              onIssueCode={handleIssueCode}
              onUnlock={handleUnlock}
              onRevokeSessions={handleRevokeSessions}
              onDisable={handleDisable}
              onReactivate={handleReactivate}
            />
          )}
        </div>
      </div>

      <ReauthModal
        isOpen={reauthOpen}
        onClose={() => {
          pendingRetryRef.current = null;
          setReauthOpen(false);
        }}
        onConfirmed={() => {
          setReauthOpen(false);
          const fn = pendingRetryRef.current;
          pendingRetryRef.current = null;
          if (fn) void fn();
        }}
      />

      <IssuedCodeModal issued={issuedCode} onClose={() => setIssuedCode(null)} />
    </div>
  );
};
