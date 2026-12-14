import React from "react";
import { Activity, ClipboardList, Lock } from "lucide-react";
import {
  AccountResponsibilities,
  AccountSummary,
  SecurityEventItem,
} from "../../lib/types";
import { formatSecurityEventAction } from "../../lib/accounts-api";
import { Badge } from "../../components/ui/Badge";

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
