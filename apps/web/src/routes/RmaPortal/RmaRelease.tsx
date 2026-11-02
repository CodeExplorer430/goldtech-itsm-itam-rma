import React, { useState, useEffect } from "react";
import { useParams, Link } from "react-router-dom";
import {
  ArrowLeft,
  PackageCheck,
  Printer,
  ShieldCheck,
  User,
  Clock,
  CheckCircle2,
  FileText,
  AlertCircle,
  Building,
} from "lucide-react";
import { CustomerRmaCase, RmaStatus } from "../../lib/types";
import { INITIAL_RMA_CASES } from "../../lib/dev-fixtures";
import { apiClient, ApiError } from "../../lib/api-client";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const RmaRelease: React.FC = () => {
  const { id } = useParams<{ id: string }>();

  const [rmaCase, setRmaCase] = useState<CustomerRmaCase | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isUsingDevMock, setIsUsingDevMock] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [recipientName, setRecipientName] = useState("");
  const [recipientIdRef, setRecipientIdRef] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);

  useEffect(() => {
    async function fetchCase() {
      if (!id) return;
      setIsLoading(true);

      try {
        const res = await apiClient<CustomerRmaCase>(`/api/v1/product-service-cases/${id}`);
        setRmaCase(res.data);
        setIsUsingDevMock(false);
      } catch (err) {
        const fallback = INITIAL_RMA_CASES.find((c) => c.id === id || c.caseNumber === id);
        if (fallback) {
          setRmaCase(fallback);
          setIsUsingDevMock(true);
        } else {
          setErrorMessage(`RMA Service Case "${id}" not found.`);
        }
      } finally {
        setIsLoading(false);
      }
    }

    fetchCase();
  }, [id]);

  const handleRelease = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!recipientName.trim()) {
      setErrorMessage("Recipient name is required for return release.");
      return;
    }

    setIsSubmitting(true);
    setErrorMessage(null);

    try {
      await apiClient(`/api/v1/product-service-cases/${id}/release`, {
        method: "POST",
        body: JSON.stringify({
          releasedTo: recipientName.trim(),
          recipientDocumentRef: recipientIdRef.trim(),
        }),
      });

      setSuccessMessage("Product release recorded successfully.");
      setRmaCase((prev) => (prev ? { ...prev, status: "Released", releasedTo: recipientName } : null));
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "Release endpoint POST /api/v1/product-service-cases/:id/release is scheduled for Milestone E. Form validated."
          );
        } else {
          setErrorMessage(`[${err.code || "Error"}] ${err.problem.detail || err.problem.title}`);
        }
      } else {
        setErrorMessage("Service case release endpoint unavailable. Synthetic writes are blocked.");
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  const handlePrint = () => {
    window.print();
  };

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

  if (isLoading) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading service case #{id}...</p>
      </div>
    );
  }

  if (!rmaCase) {
    return (
      <div className="max-w-md mx-auto py-16 text-center space-y-3">
        <ShieldCheck className="h-10 w-10 text-status-danger mx-auto" />
        <h2 className="text-base font-bold text-text-primary">Case Not Found</h2>
        <p className="text-xs text-text-secondary">{errorMessage || `No case found with identifier ${id}.`}</p>
        <Link to="/rma">
          <Button variant="outline" size="sm">
            Return to RMA Desk
          </Button>
        </Link>
      </div>
    );
  }

  return (
    <div className="max-w-4xl mx-auto space-y-4">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3">
          <Link to="/rma" className="text-text-secondary hover:text-text-primary print:hidden">
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <div className="flex items-center gap-2">
              <span className="font-mono text-lg font-bold text-brand-primary">{rmaCase.caseNumber}</span>
              {getRmaStatusBadge(rmaCase.status)}
              <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
                Stitch W-R2
              </span>
            </div>
            <p className="text-xs text-text-secondary">
              Customer: <span className="font-semibold text-text-primary">{rmaCase.customerName}</span>
              {rmaCase.retailerName && <span> &bull; Retailer: {rmaCase.retailerName}</span>}
            </p>
          </div>
        </div>

        <div className="flex items-center gap-2 print:hidden">
          <Button variant="outline" size="sm" onClick={handlePrint} className="gap-1.5">
            <Printer className="h-3.5 w-3.5" />
            <span>Print Release Slip</span>
          </Button>
        </div>
      </div>

      {isUsingDevMock && (
        <div className="rounded-lg border border-status-warning/30 bg-brand-gold-soft p-3 text-xs text-text-primary flex items-start gap-2 shadow-2xs print:hidden">
          <ShieldCheck className="h-4 w-4 text-status-warning shrink-0 mt-0.5" />
          <div className="text-3xs text-text-secondary leading-relaxed">
            <strong className="text-text-primary">Preview Fixture:</strong> Displaying validated record for {rmaCase.caseNumber}. Monolith endpoints for RMA release are scheduled for Milestone E.
          </div>
        </div>
      )}

      {errorMessage && (
        <div className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger print:hidden">
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{errorMessage}</div>
        </div>
      )}

      {successMessage && (
        <div className="flex items-start gap-2 rounded-lg border border-status-success/30 bg-status-success/10 p-3.5 text-xs text-status-success print:hidden">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{successMessage}</div>
        </div>
      )}

      {/* Main Content Grid */}
      <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
        {/* Left Column: Product & Assessment Details */}
        <div className="md:col-span-2 space-y-4">
          {/* Intake Assessment Card */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <PackageCheck className="h-3.5 w-3.5" />
              <span>Intake & Product Details</span>
            </h2>

            <div className="grid grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Product Model</span>
                <span className="font-medium text-text-primary">{rmaCase.productModel}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Product Serial Number</span>
                <span className="font-mono font-medium text-text-primary">{rmaCase.productSerialNumber}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Received At</span>
                <span className="text-text-primary">{new Date(rmaCase.receivedAt).toLocaleString()}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Customer Contact</span>
                <span className="text-text-primary">{rmaCase.customerContact}</span>
              </div>
              <div className="col-span-2">
                <span className="block text-3xs text-text-secondary">Intake Physical Condition</span>
                <span className="text-text-primary">{rmaCase.intakeCondition}</span>
              </div>
              <div className="col-span-2">
                <span className="block text-3xs text-text-secondary">Reported Customer Fault</span>
                <div className="rounded-md bg-canvas p-2.5 text-xs text-text-primary whitespace-pre-wrap mt-0.5 border border-border-default">
                  {rmaCase.reportedFault}
                </div>
              </div>
            </div>
          </div>

          {/* Technical Assessment Visibility (WPF Domain Reference) */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <FileText className="h-3.5 w-3.5" />
              <span>Technical Assessment Summary (Read-Only)</span>
            </h2>

            <div className="text-xs space-y-2">
              <p className="text-3xs text-text-secondary">
                Technical diagnostic inspection and component repair verification are performed on the WPF Service Workbench per platform architecture.
              </p>
              <div className="rounded-md bg-surface-secondary p-3 border border-border-default space-y-1 text-xs">
                <div className="flex items-center justify-between font-semibold text-text-primary">
                  <span>Diagnostic Stage: {rmaCase.status}</span>
                  <span className="text-3xs font-mono text-text-secondary">Station Workbench 02</span>
                </div>
                <p className="text-3xs text-text-secondary leading-relaxed">
                  Assessment records, diagnostic telemetry, and component replacement history remain immutable and synchronized from the technician workbench.
                </p>
              </div>
            </div>
          </div>

          {/* Release Execution Form (Printable Hidden) */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3 print:hidden">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <ShieldCheck className="h-3.5 w-3.5" />
              <span>Authorized Return Release Execution</span>
            </h2>

            {rmaCase.status === "Released" ? (
              <div className="rounded-md bg-surface-secondary p-3 text-xs text-text-primary flex items-center gap-2">
                <CheckCircle2 className="h-4 w-4 text-status-success" />
                <span>
                  Equipment released to <strong>{rmaCase.releasedTo || "Authorized Representative"}</strong>.
                </span>
              </div>
            ) : (
              <form onSubmit={handleRelease} className="space-y-3">
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                  <div>
                    <label htmlFor="recipient-name-input" className="block text-3xs font-semibold text-text-primary mb-1">
                      Recipient / Agent Name *
                    </label>
                    <input
                      id="recipient-name-input"
                      type="text"
                      required
                      placeholder="e.g. Maria Santos (Authorized Courier)"
                      value={recipientName}
                      onChange={(e) => setRecipientName(e.target.value)}
                      className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
                    />
                  </div>

                  <div>
                    <label htmlFor="recipient-id-input" className="block text-3xs font-semibold text-text-primary mb-1">
                      Government ID / Release Auth Reference
                    </label>
                    <input
                      id="recipient-id-input"
                      type="text"
                      placeholder="e.g. DL-0912-33419"
                      value={recipientIdRef}
                      onChange={(e) => setRecipientIdRef(e.target.value)}
                      className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none"
                    />
                  </div>
                </div>

                <div className="flex items-center justify-end gap-2 pt-2">
                  <Button type="submit" variant="primary" size="sm" isLoading={isSubmitting} className="gap-1.5 bg-brand-primary">
                    <CheckCircle2 className="h-3.5 w-3.5" />
                    <span>Authorize & Commit Product Release</span>
                  </Button>
                </div>
              </form>
            )}
          </div>
        </div>

        {/* Right Column: Physical Return Slip Card (Printable) */}
        <div>
          <div className="rounded-xl border-2 border-border-default bg-white p-5 shadow-2xs space-y-4 print:border-black print:shadow-none">
            <div className="border-b border-border-default pb-3 print:border-black text-center">
              <span className="text-3xs font-black tracking-widest text-brand-primary uppercase block">
                Goldtech International Distributors
              </span>
              <span className="text-3xs text-text-secondary uppercase tracking-wider">
                Product RMA Return Acknowledgment
              </span>
            </div>

            <div className="space-y-2 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">RMA Case Number</span>
                <span className="font-mono font-bold text-text-primary">{rmaCase.caseNumber}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Customer</span>
                <span className="font-semibold text-text-primary">{rmaCase.customerName}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Product Model</span>
                <span className="text-text-primary">{rmaCase.productModel}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Serial Number</span>
                <span className="font-mono text-3xs text-text-primary">{rmaCase.productSerialNumber}</span>
              </div>
            </div>

            {/* Physical Signature Line Outside System */}
            <div className="border-t border-border-default pt-6 print:border-black space-y-4">
              <div className="text-3xs text-text-secondary text-center leading-tight">
                I hereby acknowledge receipt of the serviced hardware in the condition stated.
              </div>

              <div className="pt-8 border-b border-border-default print:border-black text-center">
                <span className="text-3xs text-text-secondary block">Recipient Physical Signature</span>
              </div>

              <div className="grid grid-cols-2 gap-2 text-3xs text-text-secondary pt-1">
                <div>Printed Name: _________________</div>
                <div>Date: ________________________</div>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
};
