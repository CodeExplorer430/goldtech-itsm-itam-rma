import React, { useRef, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import {
  ArrowLeft,
  User,
  Barcode,
  FileText,
  ShieldCheck,
  ShieldAlert,
  Send,
  AlertCircle,
} from "lucide-react";
import { CaseDto, IntakeRequest } from "../../lib/types";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Button, buttonVariants } from "../../components/ui/Button";

export const RmaIntake: React.FC = () => {
  const navigate = useNavigate();
  const { isServiceStaff } = useAuth();

  const [customerReference, setCustomerReference] = useState("");
  const [model, setModel] = useState("");
  const [serialNumber, setSerialNumber] = useState("");
  const [intakeCondition, setIntakeCondition] = useState("");
  const [reportedIssue, setReportedIssue] = useState("");

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const pendingKeyRef = useRef<PendingCommandKeyState | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage(null);

    const payload: IntakeRequest = {
      customerReference: customerReference.trim(),
      model: model.trim(),
      serialNumber: serialNumber.trim(),
      reportedIssue: reportedIssue.trim(),
      intakeCondition: intakeCondition.trim(),
    };

    if (
      !payload.customerReference ||
      !payload.model ||
      !payload.serialNumber ||
      !payload.reportedIssue ||
      !payload.intakeCondition
    ) {
      setErrorMessage(
        "Customer reference, product model, serial number, intake condition, and reported issue are all required."
      );
      return;
    }

    if (
      payload.customerReference.length > 200 ||
      payload.model.length > 200 ||
      payload.serialNumber.length > 200
    ) {
      setErrorMessage("Customer reference, model, and serial number must each be 200 characters or fewer.");
      return;
    }

    if (
      payload.reportedIssue.length > 10000 ||
      payload.intakeCondition.length > 10000
    ) {
      setErrorMessage("Reported issue and intake condition must each be 10000 characters or fewer.");
      return;
    }

    const fingerprint = buildCommandFingerprint("/api/v1/product-service-cases", null, payload);
    const keyState = resolvePendingCommandKey(pendingKeyRef.current, fingerprint);
    pendingKeyRef.current = keyState;

    setIsSubmitting(true);
    try {
      const res = await apiClient<CaseDto>("/api/v1/product-service-cases", {
        method: "POST",
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingKeyRef.current = null;
      navigate(`/rma/release/${res.data.case.id}`);
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingKeyRef.current = null;
      }

      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "Customer product intake is not enabled on this server."
          );
        } else if (err.status === 403) {
          setErrorMessage(
            formatApiError(
              err,
              "Service staff permission is required to record customer product intake."
            )
          );
        } else if (err.status === 401) {
          setErrorMessage("Your session expired. Please sign in again.");
        } else {
          setErrorMessage(formatApiError(err, "Could not save customer product intake."));
        }
      } else {
        setErrorMessage(
          "Could not reach the server. Please try again shortly."
        );
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="w-full space-y-5">
      {/* Header */}
      <div className="flex items-center gap-3">
        <Link to="/rma" aria-label="Back to RMA Desk" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Customer Product Intake</h1>
          <p className="text-xs text-text-secondary">
            Receive customer or retailer products for assessment. Case and return references are assigned automatically.
          </p>
        </div>
      </div>

      {!isServiceStaff && (
        <div
          role="status"
          className="flex items-start gap-2.5 rounded-lg border border-status-warning/30 bg-status-warning/10 p-3.5 text-xs text-status-warning"
        >
          <ShieldAlert className="h-4 w-4 shrink-0 mt-0.5" />
          <div>
            <strong className="font-semibold">Service Staff Permission Required:</strong> Your account cannot record customer product intake.
          </div>
        </div>
      )}

      {errorMessage && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="leading-relaxed">{errorMessage}</div>
        </div>
      )}

      {/* Form & Domain Boundary Context */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        <form
          onSubmit={handleSubmit}
          className="lg:col-span-8 space-y-4 rounded-xl border border-border-default bg-surface-pure p-5 sm:p-6"
        >
          {/* Customer Reference */}
        <div className="space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <User className="h-3.5 w-3.5" />
            <span>Customer / Retailer Reference</span>
          </h2>

          <div>
            <div className="flex justify-between items-center mb-1">
              <label
                htmlFor="customer-reference-input"
                className="block text-3xs font-semibold text-text-primary"
              >
                Customer / Retailer Reference <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {customerReference.length}/200
              </span>
            </div>
            <input
              id="customer-reference-input"
              type="text"
              required
              maxLength={200}
              placeholder="e.g. Octagon Superstore / Account Ref #4821"
              value={customerReference}
              onChange={(e) => setCustomerReference(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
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
              <div className="flex justify-between items-center mb-1">
                <label
                  htmlFor="product-model-input"
                  className="block text-3xs font-semibold text-text-primary"
                >
                  Product Model <span className="text-status-danger">*</span>
                </label>
                <span className="text-3xs text-text-secondary font-mono tabular-nums">
                  {model.length}/200
                </span>
              </div>
              <input
                id="product-model-input"
                type="text"
                required
                maxLength={200}
                placeholder="e.g. Asus ROG Swift PG279QM 240Hz"
                value={model}
                onChange={(e) => setModel(e.target.value)}
                className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>

            <div>
              <div className="flex justify-between items-center mb-1">
                <label
                  htmlFor="product-serial-input"
                  className="block text-3xs font-semibold text-text-primary"
                >
                  OEM Product Serial Number <span className="text-status-danger">*</span>
                </label>
                <span className="text-3xs text-text-secondary font-mono tabular-nums">
                  {serialNumber.length}/200
                </span>
              </div>
              <input
                id="product-serial-input"
                type="text"
                required
                maxLength={200}
                placeholder="e.g. SN-ASUS-9920141"
                value={serialNumber}
                onChange={(e) => setSerialNumber(e.target.value)}
                className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs font-mono text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>
        </div>

        {/* Physical Condition & Reported Issue */}
        <div className="space-y-3 pt-2">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <FileText className="h-3.5 w-3.5" />
            <span>Intake Condition &amp; Reported Issue</span>
          </h2>

          <div>
            <div className="flex justify-between items-center mb-1">
              <label
                htmlFor="intake-condition-input"
                className="block text-3xs font-semibold text-text-primary"
              >
                Physical Intake Condition &amp; Included Accessories{" "}
                <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {intakeCondition.length}/10000
              </span>
            </div>
            <input
              id="intake-condition-input"
              type="text"
              required
              maxLength={10000}
              placeholder="e.g. Original box present, power adapter included, minor scratches on base"
              value={intakeCondition}
              onChange={(e) => setIntakeCondition(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <div className="flex justify-between items-center mb-1">
              <label
                htmlFor="reported-issue-input"
                className="block text-3xs font-semibold text-text-primary"
              >
                Customer Reported Issue <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {reportedIssue.length}/10000
              </span>
            </div>
            <textarea
              id="reported-issue-input"
              required
              rows={4}
              maxLength={10000}
              placeholder="Provide exact customer symptom narrative verbatim..."
              value={reportedIssue}
              onChange={(e) => setReportedIssue(e.target.value)}
              className="w-full rounded-md border border-border-default bg-canvas p-3 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        {/* Action Controls */}
        <div className="flex flex-wrap items-center justify-end gap-2 pt-3 border-t border-border-default">
          <Link to="/rma" className={buttonVariants({ variant: "outline", size: "sm" })}>
            Cancel
          </Link>
          <Button
            type="submit"
            variant="primary"
            size="sm"
            isLoading={isSubmitting}
            className="gap-1.5 bg-brand-primary"
          >
            <Send className="h-3.5 w-3.5" />
            <span>Register Customer Product Intake</span>
          </Button>
        </div>
      </form>

        <aside className="lg:col-span-4 space-y-4">
          <div className="rounded-xl border border-brand-primary/20 bg-surface-secondary p-4 text-xs text-text-secondary space-y-1.5">
            <div className="flex items-center gap-1.5 font-semibold text-text-primary">
              <ShieldCheck className="h-3.5 w-3.5 text-brand-primary shrink-0" />
              <span>Third-Party Customer Product Boundary</span>
            </div>
            <p className="text-3xs leading-relaxed">
              This intake form applies only to customer and retailer products sent in for service. Company-owned hardware is managed under Company Equipment.
            </p>
          </div>
        </aside>
      </div>
    </div>
  );
};
