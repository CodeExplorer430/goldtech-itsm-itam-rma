import React, { useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import { ArrowLeft, Save, ShieldCheck } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { AssetType, AssetStatus } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { Alert } from "../../components/ui/Alert";

export const AssetCreate: React.FC = () => {
  const navigate = useNavigate();
  const { canAdminAssets } = useAuth();

  const [serviceTag, setServiceTag] = useState(`GT-AST-2026-${Math.floor(1000 + Math.random() * 9000)}`);
  const [assetType, setAssetType] = useState<AssetType>("Laptop");
  const [makeModel, setMakeModel] = useState("");
  const [serialNumber, setSerialNumber] = useState("");
  const [department, setDepartment] = useState("Information Technology");
  const [assignedUser, setAssignedUser] = useState("");
  const [location, setLocation] = useState("Main HQ - Floor 2");
  const [status, setStatus] = useState<AssetStatus>("InService");
  const [specs, setSpecs] = useState("CPU: Intel Core i7, RAM: 16GB, Storage: 512GB SSD");
  const [isSubmitting, setIsSubmitting] = useState(false);

  if (!canAdminAssets) {
    return (
      <div className="max-w-2xl mx-auto py-12">
        <Alert type="error" title="Access Denied">
          Equipment registration is an IT-restricted administrative function. Ordinary employee roles cannot register assets.
        </Alert>
      </div>
    );
  }

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setIsSubmitting(true);

    setTimeout(() => {
      setIsSubmitting(false);
      navigate("/assets");
    }, 600);
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6">
      <div className="flex items-center gap-4">
        <Link to="/assets" className="text-slate-400 hover:text-slate-700">
          <ArrowLeft className="h-5 w-5" />
        </Link>
        <div>
          <h1 className="text-2xl font-bold text-slate-900">Register Internal IT Asset</h1>
          <p className="text-sm text-slate-500 mt-0.5">
            Issue unique Goldtech service tag and generate opaque QR token for equipment tracking.
          </p>
        </div>
      </div>

      <form onSubmit={handleSubmit} className="space-y-6 rounded-2xl border border-slate-200 bg-white p-8 shadow-xs">
        <div className="flex items-center gap-2 p-3 rounded-xl bg-slate-50 border border-slate-200 text-xs text-slate-700">
          <ShieldCheck className="h-4 w-4 text-emerald-600 shrink-0" />
          <span>
            Authorized IT Asset Administrator session. Registered tags become server-authoritative.
          </span>
        </div>

        {/* Service Tag & Asset Type */}
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <div>
            <label htmlFor="service-tag" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Service Tag Identifier <span className="text-rose-500">*</span>
            </label>
            <input
              id="service-tag"
              type="text"
              required
              value={serviceTag}
              onChange={(e) => setServiceTag(e.target.value)}
              className="w-full rounded-xl border border-slate-300 font-mono px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900 bg-slate-50"
            />
          </div>
          <div>
            <label htmlFor="asset-type" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Asset Category <span className="text-rose-500">*</span>
            </label>
            <select
              id="asset-type"
              value={assetType}
              onChange={(e) => setAssetType(e.target.value as AssetType)}
              className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
            >
              <option value="Laptop">Laptop Workstation</option>
              <option value="Desktop">Desktop PC</option>
              <option value="Monitor">Display Monitor</option>
              <option value="Printer">Printer / Peripheral</option>
              <option value="NetworkGear">Switch / Router / AP</option>
              <option value="Other">Other Equipment</option>
            </select>
          </div>
        </div>

        {/* Make/Model & Serial */}
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <div>
            <label htmlFor="asset-make-model" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Manufacturer & Model <span className="text-rose-500">*</span>
            </label>
            <input
              id="asset-make-model"
              type="text"
              required
              placeholder="e.g. Lenovo ThinkPad T14 Gen 4"
              value={makeModel}
              onChange={(e) => setMakeModel(e.target.value)}
              className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>
          <div>
            <label htmlFor="asset-serial" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Hardware Serial Number <span className="text-rose-500">*</span>
            </label>
            <input
              id="asset-serial"
              type="text"
              required
              placeholder="e.g. PF-39X10A"
              value={serialNumber}
              onChange={(e) => setSerialNumber(e.target.value)}
              className="w-full rounded-xl border border-slate-300 font-mono px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>
        </div>

        {/* Custody Assignment */}
        <div className="rounded-xl border border-slate-200 bg-slate-50/50 p-5 space-y-4">
          <h3 className="text-xs font-bold uppercase tracking-wider text-slate-500">
            Custody & Physical Allocation
          </h3>
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
            <div>
              <label htmlFor="asset-dept" className="block text-xs font-semibold text-slate-700 mb-1">
                Allocated Department <span className="text-rose-500">*</span>
              </label>
              <select
                id="asset-dept"
                value={department}
                onChange={(e) => setDepartment(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              >
                <option value="Information Technology">Information Technology</option>
                <option value="Logistics">Logistics & Warehousing</option>
                <option value="Finance">Finance & Accounting</option>
                <option value="Sales">Sales & Marketing</option>
                <option value="Executive">Executive Office</option>
              </select>
            </div>
            <div>
              <label htmlFor="asset-user" className="block text-xs font-semibold text-slate-700 mb-1">
                Assigned Custodian / User
              </label>
              <input
                id="asset-user"
                type="text"
                placeholder="e.g. Juan dela Cruz (Optional)"
                value={assignedUser}
                onChange={(e) => setAssignedUser(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>
            <div>
              <label htmlFor="asset-location" className="block text-xs font-semibold text-slate-700 mb-1">
                Room / Rack / Desk Location <span className="text-rose-500">*</span>
              </label>
              <input
                id="asset-location"
                type="text"
                required
                placeholder="e.g. Warehouse Office B"
                value={location}
                onChange={(e) => setLocation(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>
          </div>
        </div>

        {/* Specifications & Initial Status */}
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
          <div className="sm:col-span-2">
            <label htmlFor="asset-specs" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Technical Specifications
            </label>
            <input
              id="asset-specs"
              type="text"
              placeholder="e.g. CPU: i7, RAM: 32GB, Storage: 1TB NVMe"
              value={specs}
              onChange={(e) => setSpecs(e.target.value)}
              className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>
          <div>
            <label htmlFor="asset-status" className="block text-sm font-semibold text-slate-800 mb-1.5">Initial Status</label>
            <select
              id="asset-status"
              value={status}
              onChange={(e) => setStatus(e.target.value as AssetStatus)}
              className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
            >
              <option value="InService">In Service</option>
              <option value="Reserved">Reserved / Spare</option>
              <option value="InRepair">In Repair</option>
            </select>
          </div>
        </div>

        <div className="flex items-center justify-end gap-3 pt-4 border-t border-slate-100">
          <Link to="/assets">
            <Button type="button" variant="outline">
              Cancel
            </Button>
          </Link>
          <Button type="submit" variant="primary" isLoading={isSubmitting} className="gap-2">
            <Save className="h-4 w-4" />
            <span>Save & Issue Service Tag</span>
          </Button>
        </div>
      </form>
    </div>
  );
};
