import React, { useState, useEffect } from "react";
import { Link } from "react-router-dom";
import {
  PackageCheck,
  Search,
  Filter,
  PlusCircle,
  Clock,
  ShieldAlert,
  ArrowRight,
  ExternalLink,
  CheckCircle2,
} from "lucide-react";
import { CustomerRmaCase, RmaStatus } from "../../lib/types";
import { INITIAL_RMA_CASES } from "../../lib/dev-fixtures";
import { apiClient, ApiError } from "../../lib/api-client";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const RmaList: React.FC = () => {
  const [rmaCases, setRmaCases] = useState<CustomerRmaCase[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [isUsingDevMock, setIsUsingDevMock] = useState(false);
  const [searchTerm, setSearchTerm] = useState("");
  const [statusFilter, setStatusFilter] = useState<string>("all");

  useEffect(() => {
    async function loadRmaCases() {
      setIsLoading(true);

      try {
        const res = await apiClient<{ items: CustomerRmaCase[] }>("/api/v1/product-service-cases");
        setRmaCases(res.data.items || []);
        setIsUsingDevMock(false);
      } catch (err) {
        // Fall back to typed dev fixture with explicit notice
        setRmaCases(INITIAL_RMA_CASES);
        setIsUsingDevMock(true);
      } finally {
        setIsLoading(false);
      }
    }

    loadRmaCases();
  }, []);

  const filteredCases = rmaCases.filter((item) => {
    const matchesSearch =
      item.caseNumber.toLowerCase().includes(searchTerm.toLowerCase()) ||
      item.customerName.toLowerCase().includes(searchTerm.toLowerCase()) ||
      item.productModel.toLowerCase().includes(searchTerm.toLowerCase()) ||
      item.productSerialNumber.toLowerCase().includes(searchTerm.toLowerCase());

    const matchesStatus = statusFilter === "all" || item.status === statusFilter;
    return matchesSearch && matchesStatus;
  });

  const getRmaStatusBadge = (status: RmaStatus) => {
    switch (status) {
      case "Received":
        return <Badge variant="info">Received</Badge>;
      case "UnderAssessment":
        return <Badge variant="warning">Under Assessment</Badge>;
      case "AwaitingParts":
        return <Badge variant="warning">Awaiting Parts</Badge>;
      case "Repaired":
        return <Badge variant="success">Repaired</Badge>;
      case "ReadyForRelease":
        return <Badge variant="success">Ready for Release</Badge>;
      case "Released":
        return <Badge variant="neutral">Released</Badge>;
      default:
        return <Badge variant="default">{status}</Badge>;
    }
  };

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-xl font-bold text-text-primary">Customer Product Service & RMA</h1>
            <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
              External Servicing
            </span>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Customer and retailer warranty return desk. Distinct from internal company IT assets.
          </p>
        </div>

        <Link to="/rma/new">
          <Button variant="primary" size="sm" className="gap-1.5 bg-brand-primary">
            <PlusCircle className="h-3.5 w-3.5" />
            <span>Intake Customer Product</span>
          </Button>
        </Link>
      </div>

      {/* Truthful Contract Demarcation Alert */}
      {isUsingDevMock && (
        <div className="rounded-lg border border-status-warning/30 bg-brand-gold-soft p-3.5 text-xs text-text-primary flex items-start gap-2.5 shadow-2xs">
          <ShieldAlert className="h-4 w-4 text-status-warning shrink-0 mt-0.5" />
          <div className="space-y-0.5">
            <span className="font-semibold text-text-primary">
              Preview Mode (Authoritative Monolith RMA Endpoint Scheduled)
            </span>
            <p className="text-3xs text-text-secondary leading-relaxed">
              Live server routes (`/api/v1/product-service-cases`) are scheduled for backend Milestone E. Displaying validated local schema fixtures for workflow verification without simulated writes.
            </p>
          </div>
        </div>
      )}

      {/* Search and Filters */}
      <div className="flex flex-col sm:flex-row gap-2.5 items-stretch sm:items-center justify-between rounded-xl border border-border-default bg-surface-pure p-3 shadow-2xs">
        <div className="relative flex-1">
          <Search className="absolute left-3 top-2.5 h-3.5 w-3.5 text-text-secondary" />
          <input
            type="text"
            placeholder="Search RMA case number, customer, model, or serial..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas pl-9 pr-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary focus:border-brand-primary focus:outline-none focus:ring-1 focus:ring-brand-primary"
          />
        </div>

        <div className="flex items-center gap-2">
          <Filter className="h-3.5 w-3.5 text-text-secondary" />
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="rounded-md border border-border-default bg-white px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
          >
            <option value="all">All RMA Stages</option>
            <option value="Received">Received</option>
            <option value="UnderAssessment">Under Assessment</option>
            <option value="AwaitingParts">Awaiting Parts</option>
            <option value="Repaired">Repaired</option>
            <option value="ReadyForRelease">Ready for Release</option>
            <option value="Released">Released</option>
          </select>
        </div>
      </div>

      {/* Data Table */}
      <div className="overflow-hidden rounded-xl border border-border-default bg-surface-pure shadow-2xs">
        {isLoading ? (
          <div className="py-16 text-center">
            <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
            <p className="mt-2 text-xs text-text-secondary">Loading service cases...</p>
          </div>
        ) : filteredCases.length === 0 ? (
          <div className="py-16 text-center space-y-2">
            <PackageCheck className="h-8 w-8 text-text-secondary/50 mx-auto" />
            <p className="text-sm font-semibold text-text-primary">No Active Service Cases Found</p>
            <p className="text-xs text-text-secondary max-w-sm mx-auto">
              No customer product returns match your current filter settings.
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse text-xs">
              <thead>
                <tr className="border-b border-border-default bg-surface-secondary text-3xs font-bold uppercase tracking-wider text-text-secondary">
                  <th className="py-2.5 px-4">RMA Case ID</th>
                  <th className="py-2.5 px-4">Customer / Retailer</th>
                  <th className="py-2.5 px-4">Product Model & Serial</th>
                  <th className="py-2.5 px-4">Reported Fault</th>
                  <th className="py-2.5 px-4">Stage</th>
                  <th className="py-2.5 px-4">Intake Date</th>
                  <th className="py-2.5 px-4 text-right">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border-default">
                {filteredCases.map((item) => (
                  <tr key={item.id} className="hover:bg-surface-secondary/50 transition-colors">
                    <td className="py-3 px-4 font-mono font-semibold text-brand-primary">
                      {item.caseNumber}
                    </td>
                    <td className="py-3 px-4">
                      <div className="font-medium text-text-primary">{item.customerName}</div>
                      {item.retailerName && (
                        <div className="text-3xs text-text-secondary">via {item.retailerName}</div>
                      )}
                    </td>
                    <td className="py-3 px-4">
                      <div className="text-text-primary">{item.productModel}</div>
                      <div className="font-mono text-3xs text-text-secondary">{item.productSerialNumber}</div>
                    </td>
                    <td className="py-3 px-4 max-w-xs truncate text-text-secondary text-3xs" title={item.reportedFault}>
                      {item.reportedFault}
                    </td>
                    <td className="py-3 px-4">{getRmaStatusBadge(item.status)}</td>
                    <td className="py-3 px-4 text-3xs text-text-secondary">
                      {new Date(item.receivedAt).toLocaleDateString()}
                    </td>
                    <td className="py-3 px-4 text-right">
                      <Link to={`/rma/release/${item.id}`}>
                        <Button variant="outline" size="sm" className="h-7 px-2 text-3xs gap-1">
                          <span>Return Release</span>
                          <ArrowRight className="h-3 w-3" />
                        </Button>
                      </Link>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
