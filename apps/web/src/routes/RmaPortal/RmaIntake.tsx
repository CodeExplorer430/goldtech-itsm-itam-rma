import React, { useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import {
  ArrowLeft,
  PackageCheck,
  Building,
  User,
  Phone,
  Barcode,
  FileText,
  ShieldCheck,
  Send,
  AlertCircle,
} from "lucide-react";
import { CustomerRmaCase } from "../../lib/types";
import { apiClient, ApiError } from "../../lib/api-client";
import { Button } from "../../components/ui/Button";

export const RmaIntake: React.FC = () => {
  const navigate = useNavigate();

  const [customerName, setCustomerName] = useState("");
  const [customerContact, setCustomerContact] = useState("");
  const [retailerName, setRetailerName] = useState("");
  const [productModel, setProductModel] = useState("");
  const [productSerialNumber, setProductSerialNumber] = useState("");
  const [intakeCondition, setIntakeCondition] = useState("");
  const [reportedFault, setReportedFault] = useState("");

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage(null);

    if (!customerName.trim() || !productModel.trim() || !productSerialNumber.trim() || !reportedFault.trim()) {
      setErrorMessage("Customer name, product model, serial number, and reported fault are required.");
      return;
    }

    setIsSubmitting(true);
    try {
      const payload = {
        customerName: customerName.trim(),
        customerContact: customerContact.trim(),
        retailerName: retailerName.trim() || undefined,
        productModel: productModel.trim(),
        productSerialNumber: productSerialNumber.trim(),
        intakeCondition: intakeCondition.trim(),
        reportedFault: reportedFault.trim(),
      };

      const res = await apiClient<CustomerRmaCase>("/api/v1/product-service-cases", {
        method: "POST",
        body: JSON.stringify(payload),
      });

      navigate(`/rma/release/${res.data.id}`);
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "Target endpoint POST /api/v1/product-service-cases is not yet implemented on the server (Milestone E). Client-side simulation is disabled to preserve database authority."
          );
        } else {
          setErrorMessage(`[${err.code || "Error"}] ${err.problem.detail || err.problem.title}`);
        }
      } else {
        setErrorMessage(
          "Target endpoint POST /api/v1/product-service-cases is unavailable. In accordance with system policy, synthetic records are not committed locally."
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
        <Link to="/rma" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-lg font-bold text-text-primary">Customer Product RMA Intake</h1>
            <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
              Stitch W-R1
            </span>
          </div>
          <p className="text-xs text-text-secondary">
            Registers customer/retailer equipment for technical assessment. Authoritative RMA case ID is server-issued.
          </p>
        </div>
      </div>

      {errorMessage && (
        <div className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger">
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="leading-relaxed">{errorMessage}</div>
        </div>
      )}

      {/* Form */}
      <form onSubmit={handleSubmit} className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs">
        {/* Domain Isolation Notice */}
        <div className="rounded-lg border border-brand-primary/20 bg-surface-secondary p-3.5 text-xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldCheck className="h-3.5 w-3.5 text-brand-primary" />
            <span>Third-Party Customer Product Boundary:</span>
          </div>
          <p className="text-3xs leading-relaxed">
            This intake registry applies exclusively to customer and distributor equipment under warranty servicing. Company-owned IT hardware is managed separately under ITAM.
          </p>
        </div>

        {/* Customer & Retailer Information */}
        <div className="space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <User className="h-3.5 w-3.5" />
            <span>Customer & Channel Details</span>
          </h2>

          <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
            <div>
              <label htmlFor="customer-name-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Customer / Organization Name *
              </label>
              <input
                id="customer-name-input"
                type="text"
                required
                placeholder="e.g. Silicon Valley Tech Corp"
                value={customerName}
                onChange={(e) => setCustomerName(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="customer-contact-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Contact Phone / Email
              </label>
              <input
                id="customer-contact-input"
                type="text"
                placeholder="e.g. +63 917 555 1234"
                value={customerContact}
                onChange={(e) => setCustomerContact(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="retailer-name-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Retailer Channel (Optional)
              </label>
              <input
                id="retailer-name-input"
                type="text"
                placeholder="e.g. Octagon Superstore"
                value={retailerName}
                onChange={(e) => setRetailerName(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>
          </div>
        </div>

        {/* Product Information */}
        <div className="space-y-3 pt-2">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <Barcode className="h-3.5 w-3.5" />
            <span>Product Identification</span>
          </h2>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            <div>
              <label htmlFor="product-model-input" className="block text-3xs font-semibold text-text-primary mb-1">
                Product Model / Specification *
              </label>
              <input
                id="product-model-input"
                type="text"
                required
                placeholder="e.g. Asus ROG Swift PG279QM 240Hz"
                value={productModel}
                onChange={(e) => setProductModel(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>

            <div>
              <label htmlFor="product-serial-input" className="block text-3xs font-semibold text-text-primary mb-1">
                OEM Product Serial Number *
              </label>
              <input
                id="product-serial-input"
                type="text"
                required
                placeholder="e.g. SN-ASUS-9920141"
                value={productSerialNumber}
                onChange={(e) => setProductSerialNumber(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs font-mono text-text-primary focus:border-brand-primary focus:outline-none"
              />
            </div>
          </div>
        </div>

        {/* Physical Condition & Reported Fault */}
        <div className="space-y-3 pt-2">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <FileText className="h-3.5 w-3.5" />
            <span>Condition & Fault Assessment</span>
          </h2>

          <div>
            <label htmlFor="intake-condition-input" className="block text-3xs font-semibold text-text-primary mb-1">
              Physical Intake Condition & Included Accessories
            </label>
            <input
              id="intake-condition-input"
              type="text"
              placeholder="e.g. Original box present, power adapter included, minor cosmetic scratches on base"
              value={intakeCondition}
              onChange={(e) => setIntakeCondition(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
            />
          </div>

          <div>
            <label htmlFor="reported-fault-input" className="block text-3xs font-semibold text-text-primary mb-1">
              Customer Reported Fault / Observed Symptom *
            </label>
            <textarea
              id="reported-fault-input"
              required
              rows={4}
              placeholder="Provide exact customer symptom narrative verbatim..."
              value={reportedFault}
              onChange={(e) => setReportedFault(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
            />
          </div>
        </div>

        {/* Action Controls */}
        <div className="flex items-center justify-end gap-2 pt-3 border-t border-border-default">
          <Link to="/rma">
            <Button type="button" variant="outline" size="sm">
              Cancel
            </Button>
          </Link>
          <Button type="submit" variant="primary" size="sm" isLoading={isSubmitting} className="gap-1.5 bg-brand-primary">
            <Send className="h-3.5 w-3.5" />
            <span>Register Customer Product Intake</span>
          </Button>
        </div>
      </form>
    </div>
  );
};
