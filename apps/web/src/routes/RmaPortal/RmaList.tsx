import React, { useState, useEffect, useCallback } from "react";
import { Link } from "react-router-dom";
import {
  PackageCheck,
  Search,
  Filter,
  PlusCircle,
  ArrowRight,
  RefreshCw,
} from "lucide-react";
import { CaseDto, CasePage, ProductServiceStatus } from "../../lib/types";
import { apiClient, ApiError, formatApiError } from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";

export const RmaList: React.FC = () => {
  const { isServiceStaff } = useAuth();
  const [cases, setCases] = useState<CaseDto[]>([]);
  const [nextCursor, setNextCursor] = useState<number | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [hasLoadedMore, setHasLoadedMore] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [searchTerm, setSearchTerm] = useState("");
  const [statusFilter, setStatusFilter] = useState<string>("all");

  const loadRmaCases = useCallback(async (afterCursor?: number, silent = false) => {
    if (!silent) {
      setIsLoading(true);
      setErrorMessage(null);
    }

    try {
      const params = new URLSearchParams({ limit: "25" });
      if (afterCursor !== undefined && afterCursor !== null) {
        params.set("after", String(afterCursor));
      }

      const res = await apiClient<CasePage>(`/api/v1/product-service-cases?${params.toString()}`);
      const items = res.data.items || [];
      setCases((prev) =>
        afterCursor !== undefined && afterCursor !== null ? [...prev, ...items] : items
      );
      setHasLoadedMore(afterCursor !== undefined && afterCursor !== null);
      setNextCursor(res.data.nextCursor ?? null);
      setErrorMessage(null);
    } catch (err) {
      if (!silent) {
        if (afterCursor === undefined || afterCursor === null) {
          setCases([]);
          setNextCursor(null);
        }

        if (err instanceof ApiError) {
          if (err.status === 401) {
            setErrorMessage("Your session expired. Please sign in again.");
          } else if (err.status === 403) {
            setErrorMessage(
              formatApiError(
                err,
                "You do not have permission to view customer product service cases."
              )
            );
          } else if (err.status === 404) {
            setErrorMessage(
              "Customer product service is not enabled on this server."
            );
          } else {
            setErrorMessage(formatApiError(err, "Could not load customer service cases."));
          }
        } else {
          setErrorMessage("Could not reach the server to load customer service cases.");
        }
      }
    } finally {
      if (!silent) {
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    loadRmaCases();
  }, [loadRmaCases]);

  useAutoRefresh(() => loadRmaCases(undefined, true), {
    intervalMs: 30000,
    enabled: !isLoading && !hasLoadedMore,
  });

  const filteredCases = cases.filter((item) => {
    const q = searchTerm.trim().toLowerCase();
    const matchesSearch =
      !q ||
      item.rma.reference.toLowerCase().includes(q) ||
      String(item.case.number).includes(q) ||
      item.product.customerReference.toLowerCase().includes(q) ||
      item.product.model.toLowerCase().includes(q) ||
      item.product.serialNumber.toLowerCase().includes(q) ||
      item.case.reportedIssue.toLowerCase().includes(q);

    const matchesStatus = statusFilter === "all" || item.case.status === statusFilter;
    return matchesSearch && matchesStatus;
  });

  const getStatusBadge = (status: ProductServiceStatus) => {
    switch (status) {
      case "Received":
        return <Badge variant="info">Received</Badge>;
      case "Assigned":
        return <Badge variant="warning">Assigned</Badge>;
      case "Assessing":
        return <Badge variant="warning">Assessing</Badge>;
      case "Assessed":
        return <Badge variant="success">Assessed</Badge>;
      case "Released":
        return <Badge variant="neutral">Released</Badge>;
      default:
        return <Badge variant="default">{status}</Badge>;
    }
  };

  return (
    <div className="w-full space-y-4">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <div className="flex flex-wrap items-center gap-2">
            <h1 className="text-xl font-bold text-text-primary">Customer Product Service</h1>
            <span className="text-3xs text-brand-primary bg-surface-secondary border border-border-default px-2 py-0.5 rounded-full font-semibold">
              Customer / Retailer Owned
            </span>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Customer and retailer product intake, assessment, and return. Kept separate from company equipment.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => loadRmaCases()}
            disabled={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${isLoading ? "animate-spin" : ""}`} />
            <span>Sync</span>
          </Button>
          {isServiceStaff && (
            <Link
              to="/rma/new"
              className={buttonVariants({
                variant: "primary",
                size: "sm",
                className: "gap-1.5 bg-brand-primary",
              })}
            >
              <PlusCircle className="h-3.5 w-3.5" />
              <span>Intake Customer Product</span>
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

      {/* Search and Filters */}
      <div className="flex flex-wrap flex-col sm:flex-row gap-2.5 items-stretch sm:items-center justify-between rounded-xl border border-border-default bg-surface-pure p-3">
        <div className="relative flex-1 min-w-0">
          <Search className="absolute left-3 top-2.5 h-3.5 w-3.5 text-text-secondary" />
          <input
            type="text"
            aria-label="Search RMA service cases"
            placeholder="Search RMA reference, customer reference, model, or serial..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas pl-9 pr-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <Filter className="h-3.5 w-3.5 text-text-secondary" />
          <select
            aria-label="Filter RMA cases by status"
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <option value="all">All Service Stages</option>
            <option value="Received">Received</option>
            <option value="Assigned">Assigned</option>
            <option value="Assessing">Assessing</option>
            <option value="Assessed">Assessed</option>
            <option value="Released">Released</option>
          </select>
        </div>
      </div>

      {/* Data Table */}
      <div className="overflow-hidden rounded-xl border border-border-default bg-surface-pure">
        {isLoading && cases.length === 0 ? (
          <div className="py-16 text-center">
            <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
            <p className="mt-2 text-xs text-text-secondary">Loading service cases...</p>
          </div>
        ) : filteredCases.length === 0 ? (
          <div className="py-16 text-center space-y-2">
            <PackageCheck className="h-8 w-8 text-text-secondary/50 mx-auto" />
            <p className="text-sm font-semibold text-text-primary">No Active Service Cases Found</p>
            <p className="text-xs text-text-secondary max-w-sm mx-auto">
              {errorMessage
                ? "Service case records could not be retrieved from the server."
                : "No customer product returns match your current filter settings."}
            </p>
          </div>
        ) : (
          <>
            {/* Mobile Card List (< sm screens) */}
            <div className="block sm:hidden divide-y divide-border-default">
              {filteredCases.map((item) => (
                <Link
                  key={item.case.id}
                  to={`/rma/release/${item.case.id}`}
                  className="block p-3.5 hover:bg-canvas transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
                >
                  <div className="flex items-center justify-between gap-2 mb-1">
                    <span className="font-mono text-xs font-semibold text-brand-primary tabular-nums">
                      {item.rma.reference} (#{item.case.number})
                    </span>
                    {getStatusBadge(item.case.status)}
                  </div>
                  <div className="text-xs font-medium text-text-primary">{item.product.model}</div>
                  <div className="text-3xs text-text-secondary mt-1 flex flex-wrap gap-x-3 gap-y-1">
                    <span>{item.product.customerReference}</span>
                    <span>&middot;</span>
                    <span>{new Date(item.case.receivedAt).toLocaleDateString()}</span>
                  </div>
                </Link>
              ))}
            </div>

            {/* Desktop Table (>= sm screens) */}
            <div className="hidden sm:block overflow-x-auto">
              <table className="w-full text-left border-collapse text-xs">
                <thead>
                  <tr className="border-b border-border-default bg-surface-secondary text-3xs font-bold uppercase tracking-wider text-text-secondary">
                    <th scope="col" className="py-2.5 px-4">RMA Reference</th>
                    <th scope="col" className="py-2.5 px-4">Customer Reference</th>
                    <th scope="col" className="py-2.5 px-4">Product Model &amp; Serial</th>
                    <th scope="col" className="py-2.5 px-4">Reported Issue</th>
                    <th scope="col" className="py-2.5 px-4">Status</th>
                    <th scope="col" className="py-2.5 px-4">Received</th>
                    <th scope="col" className="py-2.5 px-4 text-right">Actions</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-border-default">
                  {filteredCases.map((item) => (
                    <tr key={item.case.id} className="hover:bg-surface-secondary/50 transition-colors">
                      <td className="py-3 px-4 font-mono font-semibold text-brand-primary tabular-nums whitespace-nowrap">
                        <Link to={`/rma/release/${item.case.id}`} className="hover:underline">
                          {item.rma.reference}
                        </Link>
                        <div className="text-3xs text-text-secondary font-normal">
                          Case #{item.case.number}
                        </div>
                      </td>
                      <td className="py-3 px-4 font-medium text-text-primary">
                        {item.product.customerReference}
                      </td>
                      <td className="py-3 px-4">
                        <div className="text-text-primary">{item.product.model}</div>
                        <div className="font-mono text-3xs text-text-secondary">
                          {item.product.serialNumber}
                        </div>
                      </td>
                      <td
                        className="py-3 px-4 max-w-xs xl:max-w-lg truncate text-text-secondary text-3xs"
                        title={item.case.reportedIssue}
                      >
                        {item.case.reportedIssue}
                      </td>
                      <td className="py-3 px-4">{getStatusBadge(item.case.status)}</td>
                      <td className="py-3 px-4 text-3xs text-text-secondary whitespace-nowrap">
                        {new Date(item.case.receivedAt).toLocaleDateString()}
                      </td>
                      <td className="py-3 px-4 text-right">
                        <Link
                          to={`/rma/release/${item.case.id}`}
                          className={buttonVariants({
                            variant: "outline",
                            size: "sm",
                            className: "h-7 px-2 text-3xs gap-1",
                          })}
                        >
                          <span>View Case</span>
                          <ArrowRight className="h-3 w-3" />
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {nextCursor !== null && nextCursor !== undefined && (
              <div className="p-2.5 border-t border-border-default bg-canvas text-center">
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => loadRmaCases(nextCursor)}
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
