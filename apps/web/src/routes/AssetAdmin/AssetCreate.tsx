import React, { useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import {
  ArrowLeft,
  HardDrive,
  Cpu,
  Layers,
  MapPin,
  Building,
  User,
  ShieldAlert,
  Send,
  AlertCircle,
} from "lucide-react";
import { AssetType, InternalAsset } from "../../lib/types";
import { apiClient, ApiError } from "../../lib/api-client";
import { Button } from "../../components/ui/Button";

export const AssetCreate: React.FC = () => {
  const navigate = useNavigate();

  const [assetType, setAssetType] = useState<AssetType>("Laptop");
  const [makeModel, setMakeModel] = useState("");
  const [serialNumber, setSerialNumber] = useState("");
  const [department, setDepartment] = useState("Logistics");
  const [location, setLocation] = useState("Main HQ - Floor 1");
  const [assignedToUser, setAssignedToUser] = useState("");

  // Specification fields
  const [cpu, setCpu] = useState("");
  const [ram, setRam] = useState("");
  const [storage, setStorage] = useState("");
  const [os, setOs] = useState("");

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage(null);

    if (!makeModel.trim() || !serialNumber.trim()) {
      setErrorMessage("Make/Model and Serial Number are required.");
      return;
    }

    setIsSubmitting(true);
    try {
      const payload = {
        assetType,
        makeModel: makeModel.trim(),
        serialNumber: serialNumber.trim(),
        assignedDepartment: department,
        location: location.trim(),
        assignedToUser: assignedToUser.trim() || undefined,
        specifications: {
          ...(cpu ? { CPU: cpu.trim() } : {}),
          ...(ram ? { RAM: ram.trim() } : {}),
          ...(storage ? { Storage: storage.trim() } : {}),
          ...(os ? { OS: os.trim() } : {}),
        },
      };

      const res = await apiClient<InternalAsset>("/api/v1/assets", {
        method: "POST",
        body: JSON.stringify(payload),
      });

      navigate(`/assets/${res.data.id}`);
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "Target endpoint POST /api/v1/assets is not yet implemented on the server (Milestone C). Client-side simulation is disabled to preserve database authority."
          );
        } else {
          setErrorMessage(`[${err.code || "Error"}] ${err.problem.detail || err.problem.title}`);
        }
      } else {
        setErrorMessage(
          "Target endpoint POST /api/v1/assets is unavailable. In accordance with system policy, synthetic records are not committed locally."
        );
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="max-w-3xl mx-auto space-y-4">
      {/* Header */}
      <div className="flex items-center gap-3">
        <Link to="/assets" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-lg font-bold text-text-primary">Register Internal IT Asset</h1>
            <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
              Stitch W-A3
            </span>
          </div>
          <p className="text-xs text-text-secondary">
            Enters company-owned equipment into the registry. Service tag and QR token are server-assigned.
          </p>
        </div>
      </div>

      {errorMessage && (
        <div className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger">
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="leading-relaxed">{errorMessage}</div>
        </div>
      )}

      {/* Registration Form */}
      <form onSubmit={handleSubmit} className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs">
        {/* System ID Policy Banner */}
        <div className="rounded-lg border border-brand-primary/20 bg-surface-secondary p-3.5 text-xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldAlert className="h-3.5 w-3.5 text-brand-primary" />
            <span>Authoritative Asset Identifiers:</span>
          </div>
          <p className="text-3xs leading-relaxed">
            Service tags (`GT-AST-YYYY-XXXX`) and opaque QR tokens (`gtq_v1_*`) are allocated monotonically by PostgreSQL sequences upon transaction commit. Do not enter synthetic tag numbers manually.
          </p>
        </div>

        {/* Section: Equipment Identification */}
        <div className="space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <HardDrive className="h-3.5 w-3.5" />
            <span>Hardware Identification</span>
          </h2>

          <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
            <div>
              <label htmlFor="asset-type-select" className="block text-3xs font-semibold text-text-primary mb-1">
                Equipment Category *
              </label>
              <select
                id="asset-type-select"
                value={assetType}
                onChange={(e) => setAssetType(e.target.value as AssetType)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              >
                <option value="Laptop">Laptop Workstation</option>
                <option value="Desktop">Desktop Tower / SFF</option>
                <option value="Server">Rackmount Server</option>
                <option value="Monitor">Display Monitor</option>
                <option value="NetworkGear">Switch / Router / AP</option>
                <option value="Other">Peripheral / Other</option>
              </select>
            </div>

            <div>
              <label htmlFor="make-model-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Make & Model *
              </label>
              <input
                id="make-model-input"
                type="text"
                required
                placeholder="e.g. Dell Latitude 5440"
                value={makeModel}
                onChange={(e) => setMakeModel(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="serial-number-input" className="block text-3xs font-semibold text-text-primary mb-1">
                OEM Serial Number *
              </label>
              <input
                id="serial-number-input"
                type="text"
                required
                placeholder="e.g. DL-882910-PH"
                value={serialNumber}
                onChange={(e) => setSerialNumber(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs font-mono text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>
          </div>
        </div>

        {/* Section: Custody and Location */}
        <div className="space-y-3 pt-2">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <Building className="h-3.5 w-3.5" />
            <span>Custody & Organizational Assignment</span>
          </h2>

          <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
            <div>
              <label htmlFor="department-select" className="block text-3xs font-semibold text-text-primary mb-1">
                Assigned Department *
              </label>
              <select
                id="department-select"
                value={department}
                onChange={(e) => setDepartment(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              >
                <option value="Logistics">Logistics & Warehousing</option>
                <option value="Accounting">Accounting & Finance</option>
                <option value="Engineering">Engineering & Technical Support</option>
                <option value="Sales">Sales & Marketing</option>
                <option value="Executive">Executive Office</option>
              </select>
            </div>

            <div>
              <label htmlFor="location-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Physical Building / Room *
              </label>
              <input
                id="location-input"
                type="text"
                required
                placeholder="e.g. Main HQ - Warehouse Office B"
                value={location}
                onChange={(e) => setLocation(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="custodian-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Designated Custodian (Optional)
              </label>
              <input
                id="custodian-input"
                type="text"
                placeholder="e.g. juan.employee"
                value={assignedToUser}
                onChange={(e) => setAssignedToUser(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>
          </div>
        </div>

        {/* Section: Technical Specifications */}
        <div className="space-y-3 pt-2">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <Cpu className="h-3.5 w-3.5" />
            <span>Hardware Specifications</span>
          </h2>

          <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-3">
            <div>
              <label htmlFor="cpu-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Processor / CPU
              </label>
              <input
                id="cpu-input"
                type="text"
                placeholder="e.g. Intel Core i5-1335U"
                value={cpu}
                onChange={(e) => setCpu(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="ram-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Installed Memory (RAM)
              </label>
              <input
                id="ram-input"
                type="text"
                placeholder="e.g. 16GB DDR5"
                value={ram}
                onChange={(e) => setRam(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="storage-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Primary Storage (SSD/HDD)
              </label>
              <input
                id="storage-input"
                type="text"
                placeholder="e.g. 512GB NVMe SSD"
                value={storage}
                onChange={(e) => setStorage(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="os-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Operating System
              </label>
              <input
                id="os-input"
                type="text"
                placeholder="e.g. Windows 11 Pro"
                value={os}
                onChange={(e) => setOs(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>
          </div>
        </div>

        {/* Action Buttons */}
        <div className="flex items-center justify-end gap-2 pt-3 border-t border-border-default">
          <Link to="/assets">
            <Button type="button" variant="outline" size="sm">
              Cancel
            </Button>
          </Link>
          <Button type="submit" variant="primary" size="sm" isLoading={isSubmitting} className="gap-1.5 bg-brand-primary">
            <Send className="h-3.5 w-3.5" />
            <span>Register & Request Service Tag</span>
          </Button>
        </div>
      </form>
    </div>
  );
};
