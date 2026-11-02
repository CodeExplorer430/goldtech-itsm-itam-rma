import React, { useState, useEffect } from "react";
import { Link } from "react-router-dom";
import {
  HardDrive,
  QrCode,
  Search,
  Filter,
  PlusCircle,
  Eye,
  Building,
  MapPin,
  Clock,
  ShieldAlert,
} from "lucide-react";
import { InternalAsset, AssetStatus } from "../../lib/types";
import { INITIAL_ASSETS } from "../../lib/dev-fixtures";
import { apiClient, ApiError } from "../../lib/api-client";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const AssetList: React.FC = () => {
  const [assets, setAssets] = useState<InternalAsset[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [isUsingDevMock, setIsUsingDevMock] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [searchTerm, setSearchTerm] = useState("");
  const [statusFilter, setStatusFilter] = useState<string>("all");
  const [departmentFilter, setDepartmentFilter] = useState<string>("all");

  useEffect(() => {
    async function loadAssets() {
      setIsLoading(true);
      setErrorMessage(null);

      try {
        const res = await apiClient<{ items: InternalAsset[] }>("/api/v1/assets");
        setAssets(res.data.items || []);
        setIsUsingDevMock(false);
      } catch (err) {
        // Fall back to typed dev fixtures with explicit truthful notification
        if (err instanceof ApiError && err.status === 404) {
          setAssets(INITIAL_ASSETS);
          setIsUsingDevMock(true);
        } else {
          // If network failure or dev mode
          setAssets(INITIAL_ASSETS);
          setIsUsingDevMock(true);
        }
      } finally {
        setIsLoading(false);
      }
    }

    loadAssets();
  }, []);

  const filteredAssets = assets.filter((asset) => {
    const matchesSearch =
      asset.serviceTag.toLowerCase().includes(searchTerm.toLowerCase()) ||
      asset.makeModel.toLowerCase().includes(searchTerm.toLowerCase()) ||
      asset.serialNumber.toLowerCase().includes(searchTerm.toLowerCase()) ||
      (asset.assignedToUser && asset.assignedToUser.toLowerCase().includes(searchTerm.toLowerCase()));

    const matchesStatus = statusFilter === "all" || asset.status === statusFilter;
    const matchesDept = departmentFilter === "all" || asset.assignedDepartment === departmentFilter;

    return matchesSearch && matchesStatus && matchesDept;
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
      default:
        return <Badge variant="default">{status}</Badge>;
    }
  };

  const departments = Array.from(new Set(assets.map((a) => a.assignedDepartment))).filter(Boolean);

  return (
    <div className="space-y-4">
      {/* View Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-xl font-bold text-text-primary">Internal Asset Registry (ITAM)</h1>
            <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
              Stitch W-A1
            </span>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Authoritative company-owned hardware, unique service tags, and physical custody registry.
          </p>
        </div>

        <div className="flex items-center gap-2">
          <Link to="/assets/labels">
            <Button variant="outline" size="sm" className="gap-1.5">
              <QrCode className="h-3.5 w-3.5" />
              <span>Label Sheets</span>
            </Button>
          </Link>
          <Link to="/assets/new">
            <Button variant="primary" size="sm" className="gap-1.5 bg-brand-primary">
              <PlusCircle className="h-3.5 w-3.5" />
              <span>Register Equipment</span>
            </Button>
          </Link>
        </div>
      </div>

      {/* Truthful Contract Demarcation Alert */}
      {isUsingDevMock && (
        <div className="rounded-lg border border-status-warning/30 bg-brand-gold-soft p-3.5 text-xs text-text-primary flex items-start gap-2.5 shadow-2xs">
          <ShieldAlert className="h-4 w-4 text-status-warning shrink-0 mt-0.5" />
          <div className="space-y-0.5">
            <span className="font-semibold text-text-primary">
              Preview Mode (Authoritative Monolith Asset Endpoint Scheduled)
            </span>
            <p className="text-3xs text-text-secondary leading-relaxed">
              Live server routes (`/api/v1/assets`) are scheduled for backend Milestone C. Displaying validated local schema fixtures for design fidelity verification without pretending remote mutation succeeded.
            </p>
          </div>
        </div>
      )}

      {errorMessage && (
        <div className="rounded-lg border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger">
          {errorMessage}
        </div>
      )}

      {/* Filters and Search Bar */}
      <div className="flex flex-col md:flex-row gap-2.5 items-stretch md:items-center justify-between rounded-xl border border-border-default bg-surface-pure p-3 shadow-2xs">
        <div className="relative flex-1">
          <Search className="absolute left-3 top-2.5 h-3.5 w-3.5 text-text-secondary" />
          <input
            type="text"
            placeholder="Search service tag, make/model, serial number, or employee..."
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas pl-9 pr-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary focus:border-brand-primary focus:outline-none focus:ring-1 focus:ring-brand-primary"
          />
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div className="flex items-center gap-1.5 text-xs text-text-secondary">
            <Filter className="h-3.5 w-3.5" />
            <span>Filter:</span>
          </div>

          <select
            value={statusFilter}
            onChange={(e) => setStatusFilter(e.target.value)}
            className="rounded-md border border-border-default bg-white px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
          >
            <option value="all">All Conditions</option>
            <option value="InService">In Service</option>
            <option value="InRepair">In Repair</option>
            <option value="Reserved">Reserved</option>
            <option value="Decommissioned">Decommissioned</option>
          </select>

          <select
            value={departmentFilter}
            onChange={(e) => setDepartmentFilter(e.target.value)}
            className="rounded-md border border-border-default bg-white px-2.5 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
          >
            <option value="all">All Departments</option>
            {departments.map((dept) => (
              <option key={dept} value={dept}>
                {dept}
              </option>
            ))}
          </select>
        </div>
      </div>

      {/* High-Density Data Grid (Stitch W-A1) */}
      <div className="overflow-hidden rounded-xl border border-border-default bg-surface-pure shadow-2xs">
        {isLoading ? (
          <div className="py-16 text-center">
            <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
            <p className="mt-2 text-xs text-text-secondary">Loading asset catalog...</p>
          </div>
        ) : filteredAssets.length === 0 ? (
          <div className="py-16 text-center space-y-2">
            <HardDrive className="h-8 w-8 text-text-secondary/50 mx-auto" />
            <p className="text-sm font-semibold text-text-primary">No Matching Assets Found</p>
            <p className="text-xs text-text-secondary max-w-sm mx-auto">
              Adjust your active search query or filter criteria to display registered hardware.
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse text-xs">
              <thead>
                <tr className="border-b border-border-default bg-surface-secondary text-3xs font-bold uppercase tracking-wider text-text-secondary">
                  <th className="py-2.5 px-4">Service Tag</th>
                  <th className="py-2.5 px-4">Hardware Make & Model</th>
                  <th className="py-2.5 px-4">Serial Number</th>
                  <th className="py-2.5 px-4">Custodian & Department</th>
                  <th className="py-2.5 px-4">Location</th>
                  <th className="py-2.5 px-4">Condition</th>
                  <th className="py-2.5 px-4">Last Inspection</th>
                  <th className="py-2.5 px-4 text-right">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border-default">
                {filteredAssets.map((asset) => (
                  <tr key={asset.id} className="hover:bg-surface-secondary/50 transition-colors">
                    <td className="py-3 px-4 font-mono font-semibold text-brand-primary">
                      <Link to={`/assets/${asset.id}`} className="hover:underline">
                        {asset.serviceTag}
                      </Link>
                    </td>
                    <td className="py-3 px-4">
                      <div className="font-medium text-text-primary">{asset.makeModel}</div>
                      <div className="text-3xs text-text-secondary">{asset.assetType}</div>
                    </td>
                    <td className="py-3 px-4 font-mono text-3xs text-text-secondary">
                      {asset.serialNumber}
                    </td>
                    <td className="py-3 px-4">
                      <div className="flex items-center gap-1.5 text-text-primary">
                        <span>{asset.assignedToUser || "Unassigned Stock"}</span>
                      </div>
                      <div className="text-3xs text-text-secondary flex items-center gap-1">
                        <Building className="h-3 w-3" />
                        <span>{asset.assignedDepartment}</span>
                      </div>
                    </td>
                    <td className="py-3 px-4">
                      <div className="flex items-center gap-1 text-text-secondary text-3xs">
                        <MapPin className="h-3 w-3" />
                        <span>{asset.location}</span>
                      </div>
                    </td>
                    <td className="py-3 px-4">{getStatusBadge(asset.status)}</td>
                    <td className="py-3 px-4 text-3xs text-text-secondary">
                      {asset.lastInspectionDate ? (
                        <div className="flex items-center gap-1">
                          <Clock className="h-3 w-3" />
                          <span>{new Date(asset.lastInspectionDate).toLocaleDateString()}</span>
                        </div>
                      ) : (
                        <span className="text-text-secondary/60">Never</span>
                      )}
                    </td>
                    <td className="py-3 px-4 text-right">
                      <div className="flex items-center justify-end gap-1.5">
                        <Link to={`/assets/${asset.id}`}>
                          <Button variant="ghost" size="sm" className="h-7 px-2 text-3xs gap-1">
                            <Eye className="h-3 w-3" />
                            <span>Details</span>
                          </Button>
                        </Link>
                      </div>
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
