import React from "react";
import { Activity, ClipboardList, KeyRound, Lock } from "lucide-react";
import {
  AccountResponsibilities,
  AccountSummary,
  SecurityEventItem,
  VerificationChannel,
} from "../../lib/types";
import {
  VERIFICATION_CHANNELS,
  formatSecurityEventAction,
  formatSecurityEventActor,
} from "../../lib/accounts-api";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export function toLocalDateTimeInput(iso: string | null): string {
  if (!iso) return "";
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "";
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export function isAccountExpired(account: Pick<AccountSummary, "accessExpiresAt">): boolean {
  if (!account.accessExpiresAt) return false;
  const parsed = Date.parse(account.accessExpiresAt);
  return !Number.isNaN(parsed) && parsed <= Date.now();
}

export const AccountStatusBadges: React.FC<{ account: AccountSummary }> = ({ account }) => {
  const expired = isAccountExpired(account);
  return (
    <div className="flex flex-wrap items-center gap-1.5">
      {!account.enabled ? (
        <Badge variant="danger">Disabled</Badge>
      ) : account.pendingActivation ? (
        <Badge variant="warning">Pending Activation</Badge>
      ) : expired ? (
        <Badge variant="warning">Expired</Badge>
      ) : (
        <Badge variant="success">Active</Badge>
      )}
      {account.isLockedOut && <Badge variant="danger">Locked Out</Badge>}
      {(account.isProtected || account.roles.includes("AccountAdmin")) && (
        <Badge variant="gold">Operator Managed</Badge>
      )}
    </div>
  );
};

export const AccountResponsibilitiesCard: React.FC<{
  responsibilities: AccountResponsibilities | null;
  isLoading?: boolean;
}> = ({ responsibilities, isLoading = false }) => {
  const counts = responsibilities
    ? [
        { label: "Active Tickets", value: responsibilities.activeTickets },
        { label: "Pending Tickets", value: responsibilities.pendingTickets },
        { label: "Assigned Equipment", value: responsibilities.assignedAssets },
        { label: "Custody Equipment", value: responsibilities.custodyAssets },
        { label: "Assigned RMA Cases", value: responsibilities.assignedRmaCases },
        { label: "Active Sessions", value: responsibilities.activeSessions },
      ]
    : [];

  return (
    <section
      aria-labelledby="offboarding-responsibilities-heading"
      className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3"
    >
      <h2
        id="offboarding-responsibilities-heading"
        className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2"
      >
        <ClipboardList className="h-3.5 w-3.5" aria-hidden="true" />
        <span>Offboarding Responsibilities (Counts Only)</span>
      </h2>

      {isLoading ? (
        <p className="text-xs text-text-secondary">Loading responsibility counts...</p>
      ) : !responsibilities ? (
        <p className="text-xs text-text-secondary">Responsibility counts are unavailable.</p>
      ) : (
        <>
          <div className="grid grid-cols-2 sm:grid-cols-3 gap-2.5">
            {counts.map((item) => (
              <div
                key={item.label}
                className="rounded-lg border border-border-default bg-canvas px-3 py-2.5"
              >
                <span className="block text-3xs text-text-secondary">{item.label}</span>
                <span className="font-mono text-lg font-bold text-text-primary tabular-nums">
                  {item.value}
                </span>
              </div>
            ))}
          </div>
          <p className="text-3xs text-text-secondary leading-relaxed">
            Disabling an account is never blocked by outstanding responsibilities and never
            silently reassigns work. Supervisors and Asset Administrators recover tickets, equipment
            custody, and RMA cases separately while historical attribution stays intact.
          </p>
        </>
      )}
    </section>
  );
};

export const AccountSecurityEventsCard: React.FC<{
  events: SecurityEventItem[];
  restricted?: boolean;
  isLoading?: boolean;
}> = ({ events, restricted = false, isLoading = false }) => (
  <section
    aria-labelledby="account-security-history-heading"
    className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3"
  >
    <h2
      id="account-security-history-heading"
      className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2"
    >
      <Activity className="h-3.5 w-3.5" aria-hidden="true" />
      <span>Account Security History</span>
    </h2>

    {restricted ? (
      <div className="flex items-start gap-2 rounded-lg border border-border-default bg-canvas p-3 text-xs text-text-secondary">
        <Lock className="h-4 w-4 shrink-0 mt-0.5 text-brand-primary" aria-hidden="true" />
        <span>
          Security history for protected or AccountAdmin accounts is restricted to the operator
          channel.
        </span>
      </div>
    ) : isLoading ? (
      <p className="text-xs text-text-secondary">Loading security history...</p>
    ) : events.length === 0 ? (
      <p className="text-xs text-text-secondary">No security events recorded for this account.</p>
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
                <td className="py-2 text-3xs text-text-secondary">{ev.detail || "—"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    )}
  </section>
);

export interface PasswordResetVerificationState {
  confirmed: boolean;
  channel: VerificationChannel;
  reason: string;
}

export const PasswordResetVerificationBox: React.FC<{
  state: PasswordResetVerificationState;
  busyAction: string | null;
  onChange: (next: PasswordResetVerificationState) => void;
  onIssue: () => void;
}> = ({ state, busyAction, onChange, onIssue }) => {
  const isBusyOther = busyAction !== null && busyAction !== "password_reset";
  const isBusy = busyAction === "password_reset";
  return (
    <div className="rounded-lg border border-border-default bg-canvas p-3 space-y-2.5">
      <div>
        <label
          htmlFor="reset-verification-channel"
          className="block text-3xs font-semibold text-text-primary mb-1"
        >
          Workplace Verification Channel
        </label>
        <select
          id="reset-verification-channel"
          value={state.channel}
          onChange={(e) =>
            onChange({ ...state, channel: e.target.value as VerificationChannel })
          }
          disabled={busyAction !== null}
          className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        >
          {VERIFICATION_CHANNELS.map((ch) => (
            <option key={ch} value={ch}>
              {ch}
            </option>
          ))}
        </select>
      </div>

      <div>
        <label
          htmlFor="reset-verification-reason"
          className="block text-3xs font-semibold text-text-primary mb-1"
        >
          Reason (Optional, non-sensitive, max 120 characters)
        </label>
        <input
          id="reset-verification-reason"
          type="text"
          maxLength={120}
          placeholder="e.g. Forgot password after leave"
          value={state.reason}
          onChange={(e) => onChange({ ...state, reason: e.target.value })}
          disabled={busyAction !== null}
          className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring disabled:opacity-60"
        />
      </div>

      <label className="flex items-start gap-2 text-xs text-text-primary cursor-pointer">
        <input
          id="reset-verification-confirmed"
          type="checkbox"
          checked={state.confirmed}
          onChange={(e) => onChange({ ...state, confirmed: e.target.checked })}
          disabled={busyAction !== null}
          className="mt-0.5"
        />
        <span>I verified this employee&apos;s identity through an approved workplace channel</span>
      </label>

      <Button
        type="button"
        variant="primary"
        size="sm"
        onClick={onIssue}
        isLoading={isBusy}
        disabled={!state.confirmed || isBusyOther}
        className="w-full justify-start gap-2"
      >
        <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
        <span>Issue One-Time Password Reset Code</span>
      </Button>
    </div>
  );
};
