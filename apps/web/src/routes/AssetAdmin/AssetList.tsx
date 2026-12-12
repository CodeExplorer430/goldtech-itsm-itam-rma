import React, { useState, useEffect, useCallback } from "react";
import { Link } from "react-router-dom";
import {
  HardDrive,
  QrCode,
  Search,
  Filter,
  PlusCircle,
  Eye,
  MapPin,
  Clock,
  RefreshCw,
} from "lucide-react";
import { AssetPage, AssetView } from "../../lib/types";
import { apiClient, ApiError, formatApiError } from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";

export const AssetList: React.FC = () => {
  const { isAssetAdmin } = useAuth();
  const [assets, setAssets] = useState<AssetView[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [hasLoadedMore, setHasLoadedMore] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [searchTerm, setSearchTerm] = useState("");
  const [conditionFilter, setConditionFilter] = useState<string>("all");

  const loadAssets = useCallback(async (afterCursor?: string, silent = false) => {
    if (!silent) {
      setIsLoading(true);
      setErrorMessage(null);
    }

    try {
      const params = new URLSearchParams({ limit: "25" });
      if (afterCursor) {
        params.set("after", afterCursor);
      }

      const res = await apiClient<AssetPage>(`/api/v1/assets?${params.toString()}`);
      const items = res.data.items || [];
      setAssets((prev) => (afterCursor ? [...prev, ...items] : items));
      setHasLoadedMore(Boolean(afterCursor));
      setNextCursor(res.data.nextCursor ?? null);
      setErrorMessage(null);
    } catch (err) {
      if (!silent) {
        if (!afterCursor) {
          setAssets([]);
          setNextCursor(null);
        }

        if (err instanceof ApiError) {
          if (err.status === 401) {
            setErrorMessage("Your session expired. Please sign in again.");
          } else if (err.status === 403) {
            setErrorMessage(
              formatApiError(
                err,
                "You do not have permission to view company equipment."
              )
            );
          } else if (err.status === 404) {
            setErrorMessage(
              "Company equipment list is not enabled on this server."
            );
          } else {
            setErrorMessage(formatApiError(err, "Could not load company equipment."));
          }
        } else {
          setErrorMessage("Could not reach the server to load company equipment.");
        }
      }
    } finally {
      if (!silent) {
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    loadAssets();
  }, [loadAssets]);

  useAutoRefresh(() => loadAssets(undefined, true), {
    intervalMs: 30000,
    enabled: !isLoading && !hasLoadedMore,
  });

  const filteredAssets = assets.filter((asset) => {
    const q = searchTerm.trim().toLowerCase();
    const matchesSearch =
      !q ||
      asset.serviceTag.toLowerCase().includes(q) ||
      asset.description.toLowerCase().includes(q) ||
      asset.location.toLowerCase().includes(q) ||
      asset.condition.toLowerCase().includes(q) ||
      (asset.custodianId && asset.custodianId.toLowerCase().includes(q)) ||
      (asset.technicianId && asset.technicianId.toLowerCase().includes(q));

    const matchesCondition =
      conditionFilter === "all" || asset.condition === conditionFilter;

    return matchesSearch && matchesCondition;
  });

  const conditions = Array.from(new Set(assets.map((a) => a.condition))).filter(Boolean);

  const getConditionBadge = (condition: string) => {
    const lower = condition.toLowerCase();
    if (lower.includes("good") || lower.includes("service") || lower.includes("new")) {
      return <Badge variant="success">{condition}</Badge>;
    }
    if (lower.includes("repair") || lower.includes("fair") || lower.includes("warn")) {
      return <Badge variant="warning">{condition}</Badge>;
    }
    if (lower.includes("damaged") || lower.includes("fault") || lower.includes("decomm")) {
      return <Badge variant="danger">{condition}</Badge>;
    }
    return <Badge variant="neutral">{condition}</Badge>;
  };

  return (
    <div className="w-full space-y-4">
      {/* View Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <h1 className="text-xl font-bold text-text-primary">Company Equipment</h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Company-owned hardware, service tags, and custody records.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => loadAssets()}
            disabled={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${isLoading ? "animate-spin" : ""}`} />
            <span>Sync</span>
          </Button>
          <Link
            to="/assets/labels"
            className={buttonVariants({ variant: "outline", size: "sm", className: "gap-1.5" })}
          >
            <QrCode className="h-3.5 w-3.5" />
            <span>Label Sheets</span>
          </Link>
          {isAssetAdmin && (
            <Link
              to="/assets/new"
              className={buttonVariants({
                variant: "primary",
                size: "sm",
                className: "gap-1.5 bg-brand-primary",
              })}
            >
              <PlusCircle className="h-3.5 w-3.5" />
              <span>Register Equipment</span>
            </Link>
          )}
        </div>
      </div>

      {errorMessage && (
        <div
          role="alert"
          className="rounded-lg border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
        >
          {errorMessage}
        </div>
      )}

      {/* Filters and Search Bar */}
      <div className="flex flex-wrap flex-col md:flex-row gap-2.5 items-stretch md:items-center justify-between rounded-xl border border-border-default bg-surface-pure p-3">
        <div className="relative flex-1 min-w-0">
          <Search className="absolute left-3 top-2.5 h-3.5 w-3.5 text-text-secondary" />
          <input
            type="text"
            aria-label="Search company equipment"
            placeholder="Search service tag, description, location, or custodian..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas pl-9 pr-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div className="flex items-center gap-1.5 text-xs text-text-secondary">
            <Filter className="h-3.5 w-3.5" />
            <span>Condition:</span>
          </div>

          <select
            aria-label="Filter assets by condition"
            value={conditionFilter}
            onChange={(e) => setConditionFilter(e.target.value)}
            className="rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <option value="all">All Conditions</option>
            {conditions.map((cond) => (
              <option key={cond} value={cond}>
                {cond}
              </option>
            ))}
          </select>
        </div>
      </div>

      {/* High-Density Data Grid */}
      <div className="overflow-hidden rounded-xl border border-border-default bg-surface-pure">
        {isLoading && assets.length === 0 ? (
          <div className="py-16 text-center">
            <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
            <p className="mt-2 text-xs text-text-secondary">Loading asset catalog...</p>
          </div>
        ) : filteredAssets.length === 0 ? (
          <div className="py-16 text-center space-y-2">
            <HardDrive className="h-8 w-8 text-text-secondary/50 mx-auto" />
            <p className="text-sm font-semibold text-text-primary">No Matching Assets Found</p>
            <p className="text-xs text-text-secondary max-w-sm mx-auto">
              {errorMessage
                ? "Asset records could not be retrieved from the server."
                : "Adjust your active search query or filter criteria, or register a new internal asset."}
            </p>
          </div>
        ) : (
          <>
            {/* Mobile Card List (< sm screens) */}
            <div className="block sm:hidden divide-y divide-border-default">
              {filteredAssets.map((asset) => (
                <Link
                  key={asset.id}
                  to={`/assets/${asset.id}`}
                  className="block p-3.5 hover:bg-canvas transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
                >
                  <div className="flex items-center justify-between gap-2 mb-1">
                    <span className="font-mono text-xs font-semibold text-brand-primary tabular-nums">
                      {asset.serviceTag}
                    </span>
                    {getConditionBadge(asset.condition)}
                  </div>
                  <div className="text-xs font-medium text-text-primary">{asset.description}</div>
                  <div className="text-3xs text-text-secondary mt-1 flex flex-wrap gap-x-3 gap-y-1">
                    <span>{asset.location}</span>
                    <span>&middot;</span>
                    <span className="font-mono">
                      {asset.custodianId ? `Custodian: ${asset.custodianId.slice(0, 8)}...` : "Unassigned Stock"}
                    </span>
                  </div>
                </Link>
              ))}
            </div>

            {/* Desktop Table (>= sm screens) */}
            <div className="hidden sm:block overflow-x-auto">
              <table className="w-full text-left border-collapse text-xs">
                <thead>
                  <tr className="border-b border-border-default bg-surface-secondary text-3xs font-bold uppercase tracking-wider text-text-secondary">
                    <th scope="col" className="py-2.5 px-4">Service Tag</th>
                    <th scope="col" className="py-2.5 px-4">Description</th>
                    <th scope="col" className="py-2.5 px-4">Location</th>
                    <th scope="col" className="py-2.5 px-4">Custodian</th>
                    <th scope="col" className="py-2.5 px-4">Condition</th>
                    <th scope="col" className="py-2.5 px-4">Registered</th>
                    <th scope="col" className="py-2.5 px-4 text-right">Actions</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border-default">
                  {filteredAssets.map((asset) => (
                    <tr key={asset.id} className="hover:bg-surface-secondary/50 transition-colors">
                      <td className="py-3 px-4 font-mono font-semibold text-brand-primary tabular-nums whitespace-nowrap">
                        <Link
                          to={`/assets/${asset.id}`}
                          className="hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded"
                        >
                          {asset.serviceTag}
                        </Link>
                      </td>
                      <td className="py-3 px-4">
                        <div className="font-medium text-text-primary">{asset.description}</div>
                        {asset.specifications && (
                          <div className="text-3xs text-text-secondary truncate max-w-xs xl:max-w-lg">
                            {asset.specifications}
                          </div>
                        )}
                      </td>
                      <td className="py-3 px-4">
                        <div className="flex items-center gap-1 text-text-secondary text-3xs">
                          <MapPin className="h-3 w-3 shrink-0" />
                          <span>{asset.location}</span>
                        </div>
                      </td>
                      <td className="py-3 px-4 font-mono text-3xs text-text-secondary">
                        {asset.custodianId ? `${asset.custodianId.slice(0, 8)}...` : "Unassigned Stock"}
                      </td>
                      <td className="py-3 px-4">{getConditionBadge(asset.condition)}</td>
                      <td className="py-3 px-4 text-3xs text-text-secondary whitespace-nowrap">
                        <div className="flex items-center gap-1">
                          <Clock className="h-3 w-3" />
                          <span>{new Date(asset.createdAt).toLocaleDateString()}</span>
                        </div>
                      </td>
                      <td className="py-3 px-4 text-right">
                        <Link
                          to={`/assets/${asset.id}`}
                          className={buttonVariants({
                            variant: "ghost",
                            size: "sm",
                            className: "h-7 px-2 text-3xs gap-1",
                          })}
                        >
                          <Eye className="h-3 w-3" />
                          <span>Details</span>
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {nextCursor && (
              <div className="p-2.5 border-t border-border-default bg-canvas text-center">
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => loadAssets(nextCursor)}
                  isLoading={isLoading}
                  className="text-xs"
                >
                  Load Next Page
                </Button>
              </div>
            )}
          </>
        )}
      </div>
    </div>
  );
};
