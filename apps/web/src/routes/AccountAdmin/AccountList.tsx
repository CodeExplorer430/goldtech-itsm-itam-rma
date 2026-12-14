import React, { useCallback, useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import {
  ChevronRight,
  RefreshCw,
  Search,
  ShieldAlert,
  UserPlus,
  Users,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import {
  ACCESS_CATEGORIES,
  ORDINARY_ROLES,
  listAccounts,
} from "../../lib/accounts-api";
import { formatApiError } from "../../lib/api-client";
import { AccountSummary, CreateAccountResponse } from "../../lib/types";
import { Alert } from "../../components/ui/Alert";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import { CreateAccountModal } from "../../components/accounts/CreateAccountModal";
import {
  IssuedCodeModal,
  OneTimeCodeDisplay,
} from "../../components/accounts/IssuedCodeModal";
import { ReauthModal } from "../../components/accounts/ReauthModal";
import { AccountStatusBadges } from "./AccountDetailSections";

interface AccountListProps {
  initialAccounts?: AccountSummary[];
  initialNextCursor?: string | null;
}

const ROLE_FILTER_OPTIONS = [...ORDINARY_ROLES, "AccountAdmin"] as const;

export const AccountList: React.FC<AccountListProps> = ({
  initialAccounts,
  initialNextCursor = null,
}) => {
  const { isAccountAdmin } = useAuth();

  const [accounts, setAccounts] = useState<AccountSummary[]>(initialAccounts ?? []);
  const [nextCursor, setNextCursor] = useState<string | null>(initialNextCursor);
  const [searchQuery, setSearchQuery] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [roleFilter, setRoleFilter] = useState("");
  const [categoryFilter, setCategoryFilter] = useState("");
  const [isLoading, setIsLoading] = useState(initialAccounts === undefined && isAccountAdmin);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const [createOpen, setCreateOpen] = useState(false);
  const [issuedCode, setIssuedCode] = useState<OneTimeCodeDisplay | null>(null);
  const [reauthOpen, setReauthOpen] = useState(false);
  const pendingRetryRef = useRef<(() => Promise<void>) | null>(null);

  const loadPage = useCallback(
    async (cursor?: string | null, append = false) => {
      if (!isAccountAdmin) return;
      if (append) setIsLoadingMore(true);
      else setIsLoading(true);
      setErrorMsg(null);

      try {
        const page = await listAccounts({
          q: searchQuery,
          status: statusFilter,
          role: roleFilter,
          accessCategory: categoryFilter,
          limit: 25,
          cursor: cursor ?? undefined,
        });
        setAccounts((prev) => (append ? [...prev, ...page.items] : page.items));
        setNextCursor(page.nextCursor);
      } catch (err) {
        setErrorMsg(formatApiError(err, "Could not load accounts."));
      } finally {
        setIsLoading(false);
        setIsLoadingMore(false);
      }
    },
    [isAccountAdmin, searchQuery, statusFilter, roleFilter, categoryFilter]
  );

  useEffect(() => {
    if (!isAccountAdmin || initialAccounts !== undefined) return;
    const timer = window.setTimeout(() => {
      void loadPage(null, false);
    }, 180);
    return () => window.clearTimeout(timer);
  }, [isAccountAdmin, initialAccounts, loadPage]);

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

  const handleCreated = (res: CreateAccountResponse) => {
    setCreateOpen(false);
    setIssuedCode({
      purpose: "activation",
      username: res.account.username,
      code: res.activationCode,
      expiresAt: res.expiresAt,
    });
    void loadPage(null, false);
  };

  const handleRequireReauth = (retryAction: () => Promise<void>) => {
    pendingRetryRef.current = retryAction;
    setReauthOpen(true);
  };

  const handleReauthConfirmed = () => {
    setReauthOpen(false);
    const fn = pendingRetryRef.current;
    pendingRetryRef.current = null;
    if (fn) {
      void fn();
    }
  };

  return (
    <div className="w-full space-y-5">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <h1 className="text-xl font-bold text-text-primary flex items-center gap-2">
            <Users className="h-5 w-5 text-brand-primary" aria-hidden="true" />
            <span>Account Administration</span>
          </h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Provision workplace accounts, issue one-time activation or reset codes, manage ordinary
            roles, and offboard access.
          </p>
        </div>

        <div className="flex items-center gap-2">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={() => void loadPage(null, false)}
            aria-label="Refresh accounts"
            title="Refresh accounts"
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
          <Button
            type="button"
            variant="primary"
            size="md"
            onClick={() => setCreateOpen(true)}
            className="gap-1.5"
          >
            <UserPlus className="h-4 w-4" aria-hidden="true" />
            <span>Create Account</span>
          </Button>
        </div>
      </div>

      {/* Filters */}
      <div className="rounded-xl border border-border-default bg-surface-pure p-4 grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
        <div>
          <label htmlFor="accounts-search" className="block text-3xs font-semibold text-text-secondary mb-1">
            Search
          </label>
          <div className="relative">
            <Search
              className="pointer-events-none absolute left-2.5 top-2 h-3.5 w-3.5 text-text-secondary"
              aria-hidden="true"
            />
            <input
              id="accounts-search"
              type="search"
              maxLength={120}
              placeholder="Username, name, department..."
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas pl-8 pr-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        <div>
          <label htmlFor="accounts-status" className="block text-3xs font-semibold text-text-secondary mb-1">
            Status
          </label>
          <select
            id="accounts-status"
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <option value="">All statuses</option>
            <option value="active">Active</option>
            <option value="pending">Pending Activation</option>
            <option value="disabled">Disabled</option>
            <option value="expired">Expired</option>
            <option value="locked">Locked Out</option>
          </select>
        </div>

        <div>
          <label htmlFor="accounts-role" className="block text-3xs font-semibold text-text-secondary mb-1">
            Role
          </label>
          <select
            id="accounts-role"
            value={roleFilter}
            onChange={(e) => setRoleFilter(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <option value="">All roles</option>
            {ROLE_FILTER_OPTIONS.map((role) => (
              <option key={role} value={role}>
                {role}
              </option>
            ))}
          </select>
        </div>

        <div>
          <label htmlFor="accounts-category" className="block text-3xs font-semibold text-text-secondary mb-1">
            Access Category
          </label>
          <select
            id="accounts-category"
            value={categoryFilter}
            onChange={(e) => setCategoryFilter(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <option value="">All categories</option>
            {ACCESS_CATEGORIES.map((cat) => (
              <option key={cat} value={cat}>
                {cat}
              </option>
            ))}
          </select>
        </div>
      </div>

      {errorMsg && <Alert type="error">{errorMsg}</Alert>}

      {isLoading ? (
        <div className="rounded-xl border border-border-default bg-surface-pure py-12 text-center">
          <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
          <p className="mt-2 text-xs text-text-secondary">Loading accounts...</p>
        </div>
      ) : accounts.length === 0 ? (
        <div className="rounded-xl border border-border-default bg-surface-pure py-12 px-4 text-center space-y-2">
          <ShieldAlert className="h-8 w-8 text-text-secondary mx-auto" aria-hidden="true" />
          <p className="text-sm font-semibold text-text-primary">No matching accounts found</p>
          <p className="text-xs text-text-secondary">
            Adjust your search filters or create a new pending-activation account.
          </p>
        </div>
      ) : (
        <div className="space-y-3">
          {/* Desktop Table */}
          <div className="hidden sm:block rounded-xl border border-border-default bg-surface-pure overflow-hidden">
            <div className="overflow-x-auto">
              <table className="w-full text-left text-xs">
                <thead>
                  <tr className="border-b border-border-default bg-surface-secondary/50 text-3xs uppercase tracking-wider text-text-secondary">
                    <th className="py-2.5 px-4">Account</th>
                    <th className="py-2.5 px-3">Department &amp; Category</th>
                    <th className="py-2.5 px-3">Status</th>
                    <th className="py-2.5 px-3">Roles</th>
                    <th className="py-2.5 px-4 text-right">Manage</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border-default">
                  {accounts.map((acc) => (
                    <tr key={acc.id} className="hover:bg-surface-secondary/40 transition-colors">
                      <td className="py-3 px-4">
                        <Link
                          to={`/accounts/${acc.id}`}
                          className="font-semibold text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
                        >
                          {acc.displayName || acc.username}
                        </Link>
                        <div className="font-mono text-3xs text-text-secondary">{acc.username}</div>
                      </td>
                      <td className="py-3 px-3">
                        <div className="text-text-primary">{acc.department || "—"}</div>
                        <div className="text-3xs text-text-secondary">{acc.accessCategory}</div>
                      </td>
                      <td className="py-3 px-3">
                        <AccountStatusBadges account={acc} />
                      </td>
                      <td className="py-3 px-3">
                        <div className="flex flex-wrap gap-1">
                          {acc.roles.map((r) => (
                            <Badge key={r} variant={r === "AccountAdmin" ? "gold" : "neutral"}>
                              {r}
                            </Badge>
                          ))}
                        </div>
                      </td>
                      <td className="py-3 px-4 text-right">
                        <Link
                          to={`/accounts/${acc.id}`}
                          className={buttonVariants({
                            variant: "outline",
                            size: "sm",
                            className: "gap-1",
                          })}
                        >
                          <span>Open</span>
                          <ChevronRight className="h-3 w-3" aria-hidden="true" />
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          {/* Mobile Cards */}
          <div className="sm:hidden space-y-2.5">
            {accounts.map((acc) => (
              <Link
                key={acc.id}
                to={`/accounts/${acc.id}`}
                className="block rounded-xl border border-border-default bg-surface-pure p-4 space-y-2 hover:bg-surface-secondary/40 transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
              >
                <div className="flex items-start justify-between gap-2">
                  <div>
                    <p className="text-sm font-semibold text-brand-primary">
                      {acc.displayName || acc.username}
                    </p>
                    <p className="font-mono text-3xs text-text-secondary">{acc.username}</p>
                  </div>
                  <AccountStatusBadges account={acc} />
                </div>
                <div className="text-3xs text-text-secondary">
                  {acc.department || "No department"} &middot; {acc.accessCategory}
                </div>
                <div className="flex flex-wrap gap-1">
                  {acc.roles.map((r) => (
                    <Badge key={r} variant={r === "AccountAdmin" ? "gold" : "neutral"}>
                      {r}
                    </Badge>
                  ))}
                </div>
              </Link>
            ))}
          </div>

          {nextCursor && (
            <div className="flex justify-center pt-1">
              <Button
                type="button"
                variant="outline"
                size="sm"
                isLoading={isLoadingMore}
                onClick={() => void loadPage(nextCursor, true)}
              >
                Load Next Page
              </Button>
            </div>
          )}
        </div>
      )}

      <CreateAccountModal
        isOpen={createOpen}
        onClose={() => setCreateOpen(false)}
        onCreated={handleCreated}
        onRequireReauth={handleRequireReauth}
      />

      <ReauthModal
        isOpen={reauthOpen}
        onClose={() => {
          pendingRetryRef.current = null;
          setReauthOpen(false);
        }}
        onConfirmed={handleReauthConfirmed}
      />

      <IssuedCodeModal issued={issuedCode} onClose={() => setIssuedCode(null)} />
    </div>
  );
};
