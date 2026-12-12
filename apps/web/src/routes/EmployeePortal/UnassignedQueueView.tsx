import React from "react";
import { Link } from "react-router-dom";
import { AlertCircle, Hand, Inbox, MapPin, Tag } from "lucide-react";
import { CHANNEL_LABELS } from "../../lib/directory";
import { UnassignedTicketSummary } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";

interface UnassignedQueueViewProps {
  items: UnassignedTicketSummary[];
  isLoading: boolean;
  isTechnician: boolean;
  isSupervisor: boolean;
  claimingId: string | null;
  searchTerm: string;
  errorMessage?: string | null;
  onClaim: (item: UnassignedTicketSummary) => void;
}

export const UnassignedQueueView: React.FC<UnassignedQueueViewProps> = ({
  items,
  isLoading,
  isTechnician,
  isSupervisor,
  claimingId,
  searchTerm,
  errorMessage = null,
  onClaim,
}) => {
  const safeItems = Array.isArray(items) ? items : [];
  const filtered = safeItems.filter((item) => {
    const q = searchTerm.trim().toLowerCase();
    if (!q) return true;
    return (
      (item.title ?? "").toLowerCase().includes(q) ||
      (item.id ?? "").toLowerCase().includes(q) ||
      (item.equipmentReference?.toLowerCase().includes(q) ?? false) ||
      (item.location?.toLowerCase().includes(q) ?? false) ||
      (item.department?.toLowerCase().includes(q) ?? false)
    );
  });

  const handleClaimClick = (item: UnassignedTicketSummary) => {
    if (claimingId !== null) return;
    onClaim(item);
  };

  return (
    <div className="w-full space-y-4">
      {errorMessage && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-md border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
          <div>{errorMessage}</div>
        </div>
      )}

      {/* Mobile Card List (< sm screens) */}
      <div className="block sm:hidden space-y-2.5">
        {isLoading && safeItems.length === 0 ? (
          <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
            <div className="flex flex-col items-center gap-2">
              <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
              <span className="text-xs">Loading unassigned queue...</span>
            </div>
          </div>
        ) : filtered.length === 0 ? (
          <div className="rounded-lg border border-border-default bg-surface-pure p-8 text-center text-text-secondary">
            <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" aria-hidden="true" />
            <p className="font-semibold text-text-primary text-xs">No Unassigned Requests</p>
            <p className="mt-0.5 text-3xs">
              {searchTerm
                ? "Try clearing your search text."
                : "All open support requests are currently assigned."}
            </p>
          </div>
        ) : (
          filtered.map((item) => (
            <div
              key={item.id}
              className="rounded-lg border border-border-default bg-surface-pure p-3 space-y-2"
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="font-mono text-xs font-semibold text-brand-primary">
                  {item.id.slice(0, 8)}...
                </span>
                <div className="flex items-center gap-1.5">
                  <span className="text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                    {CHANNEL_LABELS[item.sourceChannel] ?? item.sourceChannel}
                  </span>
                  <Badge variant="info">{item.status}</Badge>
                </div>
              </div>

              <h2 className="text-xs font-semibold text-text-primary line-clamp-2">
                {item.title}
              </h2>

              {(item.equipmentReference || item.location || item.department) && (
                <div className="flex flex-wrap gap-1.5 text-3xs text-text-secondary">
                  {item.equipmentReference && (
                    <span className="inline-flex items-center gap-1 rounded bg-canvas border border-border-default px-1.5 py-0.5 font-mono">
                      <Tag className="h-2.5 w-2.5" aria-hidden="true" />
                      {item.equipmentReference}
                    </span>
                  )}
                  {item.location && (
                    <span className="inline-flex items-center gap-1 rounded bg-canvas border border-border-default px-1.5 py-0.5">
                      <MapPin className="h-2.5 w-2.5" aria-hidden="true" />
                      {item.location}
                    </span>
                  )}
                  {item.department && (
                    <span className="rounded bg-canvas border border-border-default px-1.5 py-0.5">
                      {item.department}
                    </span>
                  )}
                </div>
              )}

              <div className="flex flex-wrap items-center justify-between gap-2 border-t border-border-default/60 pt-2">
                <span className="text-3xs text-text-secondary">
                  {new Date(item.createdAt).toLocaleString()}
                </span>
                <div className="flex items-center gap-1.5">
                  {isSupervisor && (
                    <Link
                      to={`/tickets/${item.id}`}
                      className={buttonVariants({ variant: "outline", size: "sm", className: "h-7 px-2 text-3xs" })}
                    >
                      Open
                    </Link>
                  )}
                  {isTechnician && (
                    <Button
                      type="button"
                      variant="primary"
                      size="sm"
                      onClick={() => handleClaimClick(item)}
                      isLoading={claimingId === item.id}
                      disabled={claimingId !== null}
                      className="h-7 px-2.5 text-3xs gap-1 bg-brand-primary"
                    >
                      <Hand className="h-3 w-3" aria-hidden="true" />
                      <span>Claim job</span>
                    </Button>
                  )}
                </div>
              </div>
            </div>
          ))
        )}
      </div>

      {/* Desktop Data Table (>= sm screens) */}
      <div className="hidden sm:block rounded-lg border border-border-default bg-surface-pure overflow-hidden">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-xs text-text-primary">
            <thead className="bg-surface-secondary border-b border-border-default text-3xs uppercase font-bold text-text-secondary h-8">
              <tr>
                <th scope="col" className="px-4 py-2 font-semibold">Reference</th>
                <th scope="col" className="px-4 py-2 font-semibold">Problem</th>
                <th scope="col" className="px-4 py-2 font-semibold">Channel</th>
                <th scope="col" className="px-4 py-2 font-semibold">Context</th>
                <th scope="col" className="px-4 py-2 font-semibold">Created</th>
                <th scope="col" className="px-4 py-2 font-semibold text-right">Action</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border-default">
              {isLoading && safeItems.length === 0 ? (
                <tr>
                  <td colSpan={6} className="px-4 py-12 text-center text-text-secondary">
                    <div className="flex flex-col items-center gap-2">
                      <div className="h-5 w-5 animate-spin rounded-full border-2 border-brand-primary border-t-transparent" />
                      <span>Loading unassigned queue...</span>
                    </div>
                  </td>
                </tr>
              ) : filtered.length === 0 ? (
                <tr>
                  <td colSpan={6} className="px-4 py-12 text-center text-text-secondary">
                    <Inbox className="mx-auto h-8 w-8 text-border-default mb-2" aria-hidden="true" />
                    <p className="font-semibold text-text-primary text-xs">No Unassigned Requests</p>
                    <p className="mt-0.5 text-3xs">
                      {searchTerm
                        ? "Try clearing your search text."
                        : "All open support requests are currently assigned."}
                    </p>
                  </td>
                </tr>
              ) : (
                filtered.map((item) => (
                  <tr key={item.id} className="hover:bg-surface-hover/50 transition-colors">
                    <td className="px-4 py-2.5 font-mono font-semibold text-brand-primary whitespace-nowrap">
                      {isSupervisor ? (
                        <Link
                          to={`/tickets/${item.id}`}
                          className="hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
                        >
                          {item.id.slice(0, 8)}...
                        </Link>
                      ) : (
                        <span>{item.id.slice(0, 8)}...</span>
                      )}
                    </td>
                    <td className="px-4 py-2.5 font-medium text-text-primary max-w-xs md:max-w-md xl:max-w-xl truncate">
                      {item.title}
                    </td>
                    <td className="px-4 py-2.5">
                      <span className="text-3xs px-1.5 py-0.5 rounded bg-surface-secondary text-text-secondary">
                        {CHANNEL_LABELS[item.sourceChannel] ?? item.sourceChannel}
                      </span>
                    </td>
                    <td className="px-4 py-2.5 text-3xs text-text-secondary">
                      {[item.equipmentReference, item.location, item.department]
                        .filter(Boolean)
                        .join(" · ") || "—"}
                    </td>
                    <td className="px-4 py-2.5 text-3xs text-text-secondary whitespace-nowrap">
                      {new Date(item.createdAt).toLocaleString()}
                    </td>
                    <td className="px-4 py-2.5 text-right whitespace-nowrap">
                      <div className="inline-flex items-center gap-1.5">
                        {isSupervisor && (
                          <Link
                            to={`/tickets/${item.id}`}
                            className={buttonVariants({
                              variant: "outline",
                              size: "sm",
                              className: "h-7 px-2 text-3xs",
                            })}
                          >
                            Assign
                          </Link>
                        )}
                        {isTechnician && (
                          <Button
                            type="button"
                            variant="primary"
                            size="sm"
                            onClick={() => handleClaimClick(item)}
                            isLoading={claimingId === item.id}
                            disabled={claimingId !== null}
                            className="h-7 px-2.5 text-3xs gap-1 bg-brand-primary"
                          >
                            <Hand className="h-3 w-3" aria-hidden="true" />
                            <span>Claim job</span>
                          </Button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
