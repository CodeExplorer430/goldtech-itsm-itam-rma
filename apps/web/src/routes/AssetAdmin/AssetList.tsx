import React, { useState } from "react";
import { Link } from "react-router-dom";
import { HardDrive, PlusCircle, QrCode, Search, Filter } from "lucide-react";
import { INITIAL_ASSETS } from "../../lib/dev-fixtures";
import { InternalAsset, AssetType, AssetStatus } from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const AssetList: React.FC = () => {
  const [assets] = useState<InternalAsset[]>(INITIAL_ASSETS);
  const [searchTerm, setSearchTerm] = useState("");
  const [typeFilter, setTypeFilter] = useState<string>("all");
  const [statusFilter, setStatusFilter] = useState<string>("all");

  const filtered = assets.filter((a) => {
    const matchesSearch =
      a.serviceTag.toLowerCase().includes(searchTerm.toLowerCase()) ||
      a.makeModel.toLowerCase().includes(searchTerm.toLowerCase()) ||
      a.serialNumber.toLowerCase().includes(searchTerm.toLowerCase()) ||
      a.assignedDepartment.toLowerCase().includes(searchTerm.toLowerCase());
    const matchesType = typeFilter === "all" || a.assetType === typeFilter;
    const matchesStatus = statusFilter === "all" || a.status === statusFilter;
    return matchesSearch && matchesType && matchesStatus;
  });

  const getStatusBadge = (status: AssetStatus) => {
    switch (status) {
      case "InService":
        return <Badge variant="success">In Service</Badge>;
      case "InRepair":
        return <Badge variant="warning">In Repair</Badge>;
      case "Reserved":
        return <Badge variant="info">Reserved</Badge>;
      case "Decommissioned":
        return <Badge variant="neutral">Decommissioned</Badge>;
    }
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-slate-900">IT Asset Administration</h1>
          <p className="text-sm text-slate-500 mt-1">
            Authoritative registry of Goldtech company-owned computer hardware and network equipment.
          </p>
        </div>
        <div className="flex items-center gap-3">
          <Link to="/assets/labels">
            <Button variant="outline" className="gap-2">
              <QrCode className="h-4 w-4" />
              <span>Print Labels</span>
            </Button>
          </Link>
          <Link to="/assets/new">
            <Button variant="primary" className="gap-2">
              <PlusCircle className="h-4 w-4" />
              <span>Register Equipment</span>
            </Button>
          </Link>
        </div>
      </div>

      {/* Search & Filters */}
      <div className="flex flex-col sm:flex-row items-center gap-3 bg-white p-3 rounded-xl border border-slate-200">
        <div className="relative flex-1 w-full">
          <Search className="absolute left-3 top-2.5 h-4 w-4 text-slate-400" />
          <input
            type="text"
            placeholder="Search by service tag, model, serial, or department..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full pl-9 pr-4 py-2 text-sm rounded-lg border border-slate-200 focus:outline-none focus:ring-2 focus:ring-slate-900"
          />
        </div>
        <div className="flex items-center gap-2 w-full sm:w-auto">
          <Filter className="h-4 w-4 text-slate-400" />
          <select
            value={typeFilter}
            onChange={(e) => setTypeFilter(e.target.value)}
            aria-label="Filter assets by type"
            className="rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm text-slate-700 focus:outline-none focus:ring-2 focus:ring-slate-900 cursor-pointer"
          >
            <option value="all">All Types</option>
            <option value="Laptop">Laptop</option>
            <option value="Desktop">Desktop</option>
            <option value="Monitor">Monitor</option>
            <option value="Printer">Printer</option>
            <option value="NetworkGear">Network Gear</option>
          </select>
          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            aria-label="Filter assets by status"
            className="rounded-lg border border-slate-200 bg-white px-3 py-2 text-sm text-slate-700 focus:outline-none focus:ring-2 focus:ring-slate-900 cursor-pointer"
          >
            <option value="all">All Statuses</option>
            <option value="InService">In Service</option>
            <option value="InRepair">In Repair</option>
            <option value="Reserved">Reserved</option>
            <option value="Decommissioned">Decommissioned</option>
          </select>
        </div>
      </div>

      {/* Assets Table */}
      <div className="rounded-xl border border-slate-200 bg-white overflow-hidden shadow-2xs">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm text-slate-600">
            <thead className="bg-slate-50 border-b border-slate-200 text-xs uppercase font-semibold text-slate-500">
              <tr>
                <th className="px-6 py-3.5">Service Tag</th>
                <th className="px-6 py-3.5">Model / Specifications</th>
                <th className="px-6 py-3.5">Type</th>
                <th className="px-6 py-3.5">Serial Number</th>
                <th className="px-6 py-3.5">Custody / Location</th>
                <th className="px-6 py-3.5">Status</th>
                <th className="px-6 py-3.5 text-right">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {filtered.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-6 py-12 text-center text-slate-400">
                    No registered assets match the selected filter.
                  </td>
                </tr>
              ) : (
                filtered.map((asset) => (
                  <tr key={asset.id} className="hover:bg-slate-50/80 transition-colors">
                    <td className="px-6 py-4 font-mono font-bold text-slate-900">
                      {asset.serviceTag}
                      <span className="block text-2xs text-slate-600 font-normal mt-0.5">
                        QR Token: {asset.opaqueToken}
                      </span>
                    </td>
                    <td className="px-6 py-4">
                      <span className="font-semibold text-slate-900 block">{asset.makeModel}</span>
                      <span className="text-xs text-slate-600">
                        {Object.entries(asset.specifications)
                          .map(([k, v]) => `${k}: ${v}`)
                          .join(" · ")}
                      </span>
                    </td>
                    <td className="px-6 py-4">
                      <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-medium bg-slate-100 text-slate-800">
                        <HardDrive className="h-3 w-3" />
                        <span>{asset.assetType}</span>
                      </span>
                    </td>
                    <td className="px-6 py-4 font-mono text-xs text-slate-700">
                      {asset.serialNumber}
                    </td>
                    <td className="px-6 py-4 text-xs">
                      <span className="font-medium text-slate-900 block">
                        {asset.assignedDepartment}
                      </span>
                      <span className="text-slate-600">
                        {asset.assignedToUser ? `Assigned to: ${asset.assignedToUser}` : asset.location}
                      </span>
                    </td>
                    <td className="px-6 py-4">{getStatusBadge(asset.status)}</td>
                    <td className="px-6 py-4 text-right">
                      <Link
                        to={`/assets/labels?tag=${encodeURIComponent(asset.serviceTag)}`}
                        className="inline-flex items-center gap-1 text-xs font-semibold text-slate-700 hover:text-slate-900 underline"
                      >
                        <QrCode className="h-3.5 w-3.5" />
                        <span>QR Label</span>
                      </Link>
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
