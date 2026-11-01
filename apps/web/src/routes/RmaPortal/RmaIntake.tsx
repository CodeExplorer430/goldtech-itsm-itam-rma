import React, { useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import { ArrowLeft, Save, ShieldCheck } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const RmaIntake: React.FC = () => {
  const navigate = useNavigate();

  const [caseNumber] = useState(`RMA-2026-${Math.floor(10000 + Math.random() * 90000)}`);
  const [customerName, setCustomerName] = useState("");
  const [customerContact, setCustomerContact] = useState("");
  const [retailerName, setRetailerName] = useState("Octagon Computer Superstore");
  const [productModel, setProductModel] = useState("");
  const [productSerialNumber, setProductSerialNumber] = useState("");
  const [reportedFault, setReportedFault] = useState("");
  const [intakeCondition, setIntakeCondition] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setIsSubmitting(true);

    setTimeout(() => {
      setIsSubmitting(false);
      navigate("/rma");
    }, 600);
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6">
      <div className="flex items-center gap-4">
        <Link to="/rma" className="text-slate-400 hover:text-slate-700">
          <ArrowLeft className="h-5 w-5" />
        </Link>
        <div>
          <h1 className="text-2xl font-bold text-slate-900">External Product Service Intake (RMA)</h1>
          <p className="text-sm text-slate-500 mt-0.5">
            Document customer or retailer defective product intake for technical warranty servicing.
          </p>
        </div>
      </div>

      <form onSubmit={handleSubmit} className="space-y-6 rounded-2xl border border-slate-200 bg-white p-8 shadow-xs">
        {/* Case Number & Integrity Alert */}
        <div className="flex items-center justify-between p-4 rounded-xl bg-slate-50 border border-slate-200">
          <div>
            <span className="text-xs font-semibold text-slate-500 uppercase tracking-wider">
              Assigned Case ID
            </span>
            <p className="font-mono text-lg font-bold text-slate-900">{caseNumber}</p>
          </div>
          <div className="flex items-center gap-1.5 text-xs text-emerald-700 font-medium">
            <ShieldCheck className="h-4 w-4" />
            <span>Authorized Customer Service Register</span>
          </div>
        </div>

        {/* Customer & Retailer Information */}
        <div className="rounded-xl border border-slate-200 bg-slate-50/50 p-5 space-y-4">
          <h3 className="text-xs font-bold uppercase tracking-wider text-slate-500">
            Client & Channel Origin
          </h3>
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
            <div>
              <label htmlFor="customer-name" className="block text-xs font-semibold text-slate-700 mb-1">
                Customer / Company Name <span className="text-rose-500">*</span>
              </label>
              <input
                id="customer-name"
                type="text"
                required
                placeholder="e.g. Nexus Technology Inc."
                value={customerName}
                onChange={(e) => setCustomerName(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>
            <div>
              <label htmlFor="customer-contact" className="block text-xs font-semibold text-slate-700 mb-1">
                Contact Phone / Email <span className="text-rose-500">*</span>
              </label>
              <input
                id="customer-contact"
                type="text"
                required
                placeholder="e.g. +63 917 123 4567"
                value={customerContact}
                onChange={(e) => setCustomerContact(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>
            <div>
              <label htmlFor="retailer-name" className="block text-xs font-semibold text-slate-700 mb-1">
                Distributor / Retailer Source
              </label>
              <select
                id="retailer-name"
                value={retailerName}
                onChange={(e) => setRetailerName(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              >
                <option value="Octagon Computer Superstore">Octagon Computer Superstore</option>
                <option value="Silicon Valley">Silicon Valley</option>
                <option value="PC Express">PC Express</option>
                <option value="Goldtech Direct Distribution">Goldtech Direct Distribution</option>
                <option value="Other Reseller">Other Reseller</option>
              </select>
            </div>
          </div>
        </div>

        {/* Product Details */}
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <div>
            <label htmlFor="product-model" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Product Brand & Model <span className="text-rose-500">*</span>
            </label>
            <input
              id="product-model"
              type="text"
              required
              placeholder="e.g. Epson EcoTank L3210 Printer"
              value={productModel}
              onChange={(e) => setProductModel(e.target.value)}
              className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>
          <div>
            <label htmlFor="product-serial" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Serial Number (From Unit) <span className="text-rose-500">*</span>
            </label>
            <input
              id="product-serial"
              type="text"
              required
              placeholder="e.g. SN-EP-8829104"
              value={productSerialNumber}
              onChange={(e) => setProductSerialNumber(e.target.value)}
              className="w-full rounded-xl border border-slate-300 font-mono px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
            />
          </div>
        </div>

        {/* Reported Problem */}
        <div>
          <label htmlFor="reported-fault" className="block text-sm font-semibold text-slate-800 mb-1.5">
            Customer Reported Fault / Defect <span className="text-rose-500">*</span>
          </label>
          <textarea
            id="reported-fault"
            required
            rows={3}
            placeholder="Record customer's exact complaint (e.g. No power when connected to mains; red indicator flashes twice)..."
            value={reportedFault}
            onChange={(e) => setReportedFault(e.target.value)}
            className="w-full rounded-xl border border-slate-300 p-4 text-sm leading-relaxed focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
          />
        </div>

        {/* Physical Condition at Intake */}
        <div>
          <label htmlFor="intake-condition" className="block text-sm font-semibold text-slate-800 mb-1.5">
            Physical Inspection at Receipt <span className="text-rose-500">*</span>
          </label>
          <input
            id="intake-condition"
            type="text"
            required
            placeholder="e.g. Original box, scratches on top casing, includes power cable & adapter"
            value={intakeCondition}
            onChange={(e) => setIntakeCondition(e.target.value)}
            className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
          />
        </div>

        <div className="flex items-center justify-end gap-3 pt-4 border-t border-slate-100">
          <Link to="/rma">
            <Button type="button" variant="outline">
              Cancel
            </Button>
          </Link>
          <Button type="submit" variant="primary" isLoading={isSubmitting} className="gap-2">
            <Save className="h-4 w-4" />
            <span>Generate Intake Receipt</span>
          </Button>
        </div>
      </form>
    </div>
  );
};
