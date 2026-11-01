import React, { useState } from "react";
import { Link } from "react-router-dom";
import { PackageCheck, PlusCircle, Search, Filter, ShieldAlert } from "lucide-react";
import { INITIAL_RMA_CASES } from "../../lib/dev-fixtures";
import { CustomerRmaCase, RmaStatus } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const RmaList: React.FC = () => {
  const [cases] = useState<CustomerRmaCase[]>(INITIAL_RMA_CASES);
  const [searchTerm, setSearchTerm] = useState("");
  const [statusFilter, setStatusFilter] = useState<string>("all");

  const filtered = cases.filter((c) => {
    const matchesSearch =
      c.caseNumber.toLowerCase().includes(searchTerm.toLowerCase()) ||
      c.customerName.toLowerCase().includes(searchTerm.toLowerCase()) ||
      c.productModel.toLowerCase().includes(searchTerm.toLowerCase()) ||
      c.productSerialNumber.toLowerCase().includes(searchTerm.toLowerCase());
    const matchesStatus = statusFilter === "all" || c.status === statusFilter;
    return matchesSearch && matchesStatus;
  });

  const getStatusBadge = (status: RmaStatus) => {
    switch (status) {
      case "Received":
        return <Badge variant="info">Received</Badge>;
      case "UnderAssessment":
        return <Badge variant="warning">Under Assessment</Badge>;
      case "AwaitingParts":
        return <Badge variant="danger">Awaiting Parts</Badge>;
      case "Repaired":
        return <Badge variant="success">Repaired</Badge>;
      case "ReadyForRelease":
        return <Badge variant="success">Ready for Release</Badge>;
      case "Released":
        return <Badge variant="neutral">Released</Badge>;
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-slate-900">External Customer RMA & Product Service</h1>
          <p className="text-sm text-slate-500 mt-1">
            Intake, tracking, and return authorization for customer-owned and retailer-serviced equipment.
          </p>
        </div>
        <Link to="/rma/new">
          <Button variant="primary" className="gap-2">
            <PlusCircle className="h-4 w-4" />
            <span>New RMA Intake</span>
          </Button>
        </Link>
      </div>

      <div className="rounded-xl border border-sky-200 bg-sky-50/50 p-4 text-xs text-sky-900 flex items-center gap-2.5">
        <ShieldAlert className="h-4 w-4 text-sky-600 shrink-0" />
        <span>
          <strong>Domain Invariant:</strong> External customer products are legally and physically distinct from internal Goldtech company-owned IT assets. Technical diagnostics and component swaps are performed in the WPF desktop workbench.
        </span>
      </div>

      {/* Filters & Search */}
      <div className="flex flex-col sm:flex-row items-center gap-3 bg-white p-3 rounded-xl border border-slate-200">
        <div className="relative flex-1 w-full">
          <Search className="absolute left-3 top-2.5 h-4 w-4 text-slate-400" />
          <input
            type="text"
            placeholder="Search by RMA #, customer, model, or serial..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full pl-9 pr-4 py-2 text-sm rounded-lg border border-slate-200 focus:outline-none focus:ring-2 focus:ring-slate-900"
          />
        </div>
        <div className="flex items-center gap-2 w-full sm:w-auto">
          <Filter className="h-4 w-4 text-slate-400" />
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            aria-label="Filter RMA cases by status"
            className="rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm text-slate-700 focus:outline-none focus:ring-2 focus:ring-slate-900 cursor-pointer"
          >
            <option value="all">All RMA Statuses</option>
            <option value="Received">Received</option>
            <option value="UnderAssessment">Under Assessment</option>
            <option value="ReadyForRelease">Ready for Release</option>
            <option value="Released">Released</option>
          </select>
        </div>
      </div>

      {/* Cases Table */}
      <div className="rounded-xl border border-slate-200 bg-white overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm text-slate-600">
            <thead className="bg-slate-50 border-b border-slate-200 text-xs uppercase font-semibold text-slate-500">
              <tr>
                <th className="px-6 py-3.5">RMA Case #</th>
                <th className="px-6 py-3.5">Customer / Retailer</th>
                <th className="px-6 py-3.5">Product Model & Serial</th>
                <th className="px-6 py-3.5">Reported Concern</th>
                <th className="px-6 py-3.5">Status</th>
                <th className="px-6 py-3.5">Intake Date</th>
                <th className="px-6 py-3.5 text-right">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {filtered.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-6 py-12 text-center text-slate-400">
                    No RMA cases found matching your criteria.
                  </td>
                </tr>
              ) : (
                filtered.map((item) => (
                  <tr key={item.id} className="hover:bg-slate-50/80 transition-colors">
                    <td className="px-6 py-4 font-mono font-bold text-slate-900">
                      {item.caseNumber}
                    </td>
                    <td className="px-6 py-4">
                      <span className="font-semibold text-slate-900 block">{item.customerName}</span>
                      <span className="text-xs text-slate-600">{item.retailerName || item.customerContact}</span>
                    </td>
                    <td className="px-6 py-4">
                      <span className="font-medium text-slate-900 block">{item.productModel}</span>
                      <span className="font-mono text-xs text-slate-600">SN: {item.productSerialNumber}</span>
                    </td>
                    <td className="px-6 py-4 text-xs text-slate-700 max-w-xs truncate">
                      {item.reportedFault}
                    </td>
                    <td className="px-6 py-4">{getStatusBadge(item.status)}</td>
                    <td className="px-6 py-4 text-xs text-slate-600 whitespace-nowrap">
                      {new Date(item.receivedAt).toLocaleDateString()}
                    </td>
                    <td className="px-6 py-4 text-right">
                      {item.status === "ReadyForRelease" ? (
                        <Link
                          to={`/rma/release/${item.id}`}
                          className="inline-flex items-center gap-1.5 px-3 py-1 rounded-md text-xs font-semibold bg-emerald-600 text-white hover:bg-emerald-700"
                        >
                          <PackageCheck className="h-3.5 w-3.5" />
                          <span>Release</span>
                        </Link>
                      ) : (
                        <span className="text-xs text-slate-600">Assessment in Desktop</span>
                      )}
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
