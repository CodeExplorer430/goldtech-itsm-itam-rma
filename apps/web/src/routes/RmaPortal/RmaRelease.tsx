import React, { useState, useEffect, useCallback, useRef } from "react";
import { useParams, Link } from "react-router-dom";
import {
  ArrowLeft,
  PackageCheck,
  Printer,
  ShieldCheck,
  CheckCircle2,
  FileText,
  AlertCircle,
  RefreshCw,
  Wrench,
} from "lucide-react";
import {
  CaseDto,
  DirectoryEntry,
  ProductServiceEvent,
  ServiceCommand,
  ServiceHistoryPage,
  ServiceReport,
} from "../../lib/types";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  isValidUuid,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import { UserDirectoryPicker } from "../../components/common/UserDirectoryPicker";
import {
  RmaHistoryPanel,
  RmaPrintableReportCard,
  RmaReleaseExecutionPanel,
  RmaStatusBadge,
} from "./RmaReleaseReport";

export const RmaRelease: React.FC<{ initialCaseDto?: CaseDto | null }> = ({
  initialCaseDto,
}) => {
  const { id } = useParams<{ id: string }>();
  const { isSupervisor, isServiceStaff } = useAuth();

  const [caseDto, setCaseDto] = useState<CaseDto | null>(initialCaseDto ?? null);
  const [history, setHistory] = useState<ProductServiceEvent[]>([]);
  const [serviceReport, setServiceReport] = useState<ServiceReport | null>(null);

  const hasInvalidRouteId = !initialCaseDto && !isValidUuid(id);
  const [isLoading, setIsLoading] = useState(!initialCaseDto && !hasInvalidRouteId);
  const [errorMessage, setErrorMessage] = useState<string | null>(hasInvalidRouteId ? "Invalid service case identifier." : null);
  const [actionErrorMsg, setActionErrorMsg] = useState<string | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);

  // Supervisor technician assignment / handover
  const [technicianId, setTechnicianId] = useState(initialCaseDto?.case.technicianId ?? "");
  const [selectedTechEntry, setSelectedTechEntry] = useState<DirectoryEntry | null>(null);
  const [assignReason, setAssignReason] = useState("");
  const [isAssigning, setIsAssigning] = useState(false);
  const pendingAssignKeyRef = useRef<PendingCommandKeyState | null>(null);

  // ServiceStaff release
  const [recipientReference, setRecipientReference] = useState("");
  const [externalApprovalReference, setExternalApprovalReference] = useState("");
  const [isReleasing, setIsReleasing] = useState(false);
  const pendingReleaseKeyRef = useRef<PendingCommandKeyState | null>(null);

  const fetchCaseBundle = useCallback(async () => {
    if (!isValidUuid(id)) {
      setCaseDto(null);
      setErrorMessage("Invalid service case identifier.");
      setIsLoading(false);
      return;
    }
    const encodedId = encodeURIComponent(id.trim());
    setIsLoading(true);
    setErrorMessage(null);

    try {
      const caseRes = await apiClient<CaseDto>(`/api/v1/product-service-cases/${encodedId}`);
      setCaseDto(caseRes.data);
      setTechnicianId(caseRes.data.case.technicianId ?? "");

      const [histRes, reportRes] = await Promise.allSettled([
        apiClient<ServiceHistoryPage>(`/api/v1/product-service-cases/${encodedId}/history?limit=25`),
        apiClient<ServiceReport>(`/api/v1/product-service-cases/${encodedId}/report`),
      ]);

      const failedSections: string[] = [];
      if (histRes.status === "fulfilled") {
        setHistory(histRes.value.data.items || []);
      } else {
        failedSections.push("service history");
      }
      if (reportRes.status === "fulfilled") {
        setServiceReport(reportRes.value.data);
      } else {
        setServiceReport(null);
        if (!(reportRes.reason instanceof ApiError && reportRes.reason.status === 404)) {
          failedSections.push("printable report");
        }
      }
      if (failedSections.length > 0) {
        setErrorMessage(
          `Partial load: failed to fetch ${failedSections.join(" and ")}. Case status remains current.`
        );
      }
    } catch (err) {
      setCaseDto(null);
      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "This customer service case was not found or is not accessible to your account."
          );
        } else if (err.status === 403) {
          setErrorMessage(
            formatApiError(err, "You do not have permission to view this service case.")
          );
        } else if (err.status === 401) {
          setErrorMessage("Your session expired. Please sign in again.");
        } else {
          setErrorMessage(formatApiError(err, "Could not load this service case."));
        }
      } else {
        setErrorMessage("Could not reach the server to load this service case.");
      }
    } finally {
      setIsLoading(false);
    }
  }, [id]);

  useEffect(() => {
    if (initialCaseDto !== undefined) return;
    fetchCaseBundle();
  }, [fetchCaseBundle, initialCaseDto]);

  const handleAssignTechnician = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!caseDto) return;
    setActionErrorMsg(null);
    setSuccessMessage(null);

    const trimmedTech = technicianId.trim();
    if (!trimmedTech) {
      setActionErrorMsg("Please select an enabled technician to assign this case.");
      return;
    }

    const trimmedReason = assignReason.trim();
    const payload: ServiceCommand = {
      technicianId: trimmedTech,
      ...(trimmedReason ? { reason: trimmedReason } : {}),
    };
    const url = `/api/v1/product-service-cases/${encodeURIComponent(caseDto.case.id)}/assign`;
    const fingerprint = buildCommandFingerprint(url, caseDto.case.version, payload);
    const keyState = resolvePendingCommandKey(pendingAssignKeyRef.current, fingerprint);
    pendingAssignKeyRef.current = keyState;

    setIsAssigning(true);
    try {
      await apiClient<CaseDto>(url, {
        method: "POST",
        version: caseDto.case.version,
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingAssignKeyRef.current = null;
      setAssignReason("");
      setSuccessMessage("Technician assigned to RMA case.");
      await fetchCaseBundle();
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingAssignKeyRef.current = null;
      }
      setActionErrorMsg(formatApiError(err, "Failed to assign technician."));
    } finally {
      setIsAssigning(false);
    }
  };

  const handleRelease = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!caseDto) return;
    setActionErrorMsg(null);
    setSuccessMessage(null);

    const trimmedRecipient = recipientReference.trim();
    const trimmedApproval = externalApprovalReference.trim();

    if (!trimmedRecipient || !trimmedApproval) {
      setActionErrorMsg(
        "Both recipient reference and external approval reference are required for return release."
      );
      return;
    }

    if (trimmedRecipient.length > 200 || trimmedApproval.length > 200) {
      setActionErrorMsg(
        "Recipient reference and external approval reference must each be 200 characters or fewer."
      );
      return;
    }

    const payload: ServiceCommand = {
      recipientReference: trimmedRecipient,
      externalApprovalReference: trimmedApproval,
    };
    const url = `/api/v1/product-service-cases/${encodeURIComponent(caseDto.case.id)}/release`;
    const fingerprint = buildCommandFingerprint(url, caseDto.case.version, payload);
    const keyState = resolvePendingCommandKey(pendingReleaseKeyRef.current, fingerprint);
    pendingReleaseKeyRef.current = keyState;

    setIsReleasing(true);
    try {
      await apiClient<CaseDto>(url, {
        method: "POST",
        version: caseDto.case.version,
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingReleaseKeyRef.current = null;
      setSuccessMessage("Product release recorded successfully.");
      await fetchCaseBundle();
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingReleaseKeyRef.current = null;
      }
      setActionErrorMsg(formatApiError(err, "Failed to release service case."));
    } finally {
      setIsReleasing(false);
    }
  };

  if (isLoading && !caseDto) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading service case #{id}...</p>
      </div>
    );
  }

  if (!caseDto) {
    return (
      <div className="max-w-md py-16 space-y-3">
        <ShieldCheck className="h-10 w-10 text-status-danger" />
        <h2 className="text-base font-bold text-text-primary">Case Not Found or Inaccessible</h2>
        <p className="text-xs text-text-secondary">
          {errorMessage || "No matching customer service case was found."}
        </p>
        <Link to="/rma" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Return to RMA Desk
        </Link>
      </div>
    );
  }

  const { case: svcCase, product, rma } = caseDto;
  const canAssign = isSupervisor && (svcCase.status === "Received" || svcCase.status === "Assigned" || svcCase.status === "Assessing");
  const isHandover = svcCase.status === "Assessing" || Boolean(svcCase.technicianId);
  const canRelease = isServiceStaff && svcCase.status === "Assessed";

  return (
    <div className="w-full space-y-5">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3">
          <Link
            to="/rma"
            aria-label="Back to RMA Desk"
            className="text-text-secondary hover:text-text-primary print:hidden"
          >
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h1 className="font-mono text-lg font-bold text-brand-primary tabular-nums">
                {rma.reference}
              </h1>
              <RmaStatusBadge status={svcCase.status} />
              <span className="font-mono text-3xs text-text-secondary tabular-nums">
                Case #{svcCase.number} &middot; Record version v{svcCase.version}
              </span>
            </div>
            <p className="text-xs text-text-secondary">
              Customer Reference:{" "}
              <span className="font-semibold text-text-primary">{product.customerReference}</span>
            </p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2 print:hidden">
          <Button
            variant="ghost"
            size="sm"
            onClick={fetchCaseBundle}
            title="Sync latest state"
            aria-label="Sync latest state"
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
          <Button variant="outline" size="sm" onClick={() => window.print()} className="gap-1.5">
            <Printer className="h-3.5 w-3.5" />
            <span>Print Service Report</span>
          </Button>
        </div>
      </div>

      {actionErrorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger print:hidden"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{actionErrorMsg}</div>
        </div>
      )}

      {successMessage && (
        <div className="flex items-start gap-2 rounded-lg border border-status-success/30 bg-status-success/10 p-3.5 text-xs text-status-success print:hidden">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{successMessage}</div>
        </div>
      )}

      {/* Main Content Grid */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        {/* Left 8 Columns: Intake, Assessment, Actions, History */}
        <div className="lg:col-span-8 space-y-5">
          {/* Intake & Product Details */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <PackageCheck className="h-3.5 w-3.5" />
              <span>Intake &amp; Customer Product Details</span>
            </h2>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Product Model</span>
                <span className="font-medium text-text-primary">{product.model}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Product Serial Number</span>
                <span className="font-mono font-medium text-text-primary">{product.serialNumber}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Received</span>
                <span className="text-text-primary">
                  {new Date(svcCase.receivedAt).toLocaleString()}
                </span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Assigned Technician</span>
                <span className="font-mono text-3xs text-text-primary break-all">
                  {svcCase.technicianId || "Unassigned"}
                </span>
              </div>
              <div className="sm:col-span-2">
                <span className="block text-3xs text-text-secondary">Intake Physical Condition</span>
                <span className="text-text-primary">{svcCase.intakeCondition}</span>
              </div>
              <div className="sm:col-span-2">
                <span className="block text-3xs text-text-secondary">Reported Customer Issue</span>
                <div className="rounded-md bg-canvas p-2.5 text-xs text-text-primary whitespace-pre-wrap mt-0.5 border border-border-default">
                  {svcCase.reportedIssue}
                </div>
              </div>
            </div>
          </div>

          {/* Supervisor Assignment / Handover */}
          {canAssign && (
            <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3 print:hidden">
              <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
                <Wrench className="h-3.5 w-3.5" />
                <span>{isHandover ? "Hand Over / Reassign Technician" : "Assign Technician"}</span>
              </h2>
              <form onSubmit={handleAssignTechnician} className="space-y-3">
                <UserDirectoryPicker
                  id="rma-assign-technician"
                  kind="technicians"
                  label="Technician"
                  value={technicianId}
                  selectedEntry={selectedTechEntry}
                  onChange={(nextId, entry) => {
                    setTechnicianId(nextId);
                    setSelectedTechEntry(entry);
                  }}
                  required
                  allowClear={false}
                  helperText={
                    svcCase.status === "Assessing"
                      ? "Hand over this in-assessment RMA case to another enabled technician."
                      : "Select an enabled technician to assess this customer product."
                  }
                />
                <div>
                  <label
                    htmlFor="rma-assign-reason"
                    className="block text-xs font-semibold text-text-primary mb-1"
                  >
                    Handover / Assignment Reason (Optional)
                  </label>
                  <input
                    id="rma-assign-reason"
                    type="text"
                    maxLength={500}
                    placeholder="e.g. Offboarding handover or workload coverage"
                    value={assignReason}
                    onChange={(e) => setAssignReason(e.target.value)}
                    disabled={isAssigning}
                    className="w-full rounded-md border border-border-default bg-canvas px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                  />
                </div>
                <div className="flex justify-end">
                  <Button
                    type="submit"
                    variant="primary"
                    size="sm"
                    disabled={!technicianId.trim()}
                    isLoading={isAssigning}
                    className="bg-brand-primary"
                  >
                    {isHandover ? "Save Technician Handover" : "Assign Technician"}
                  </Button>
                </div>
              </form>
            </div>
          )}

          {/* Technical Assessment Read-Only Summary */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <FileText className="h-3.5 w-3.5" />
              <span>Technical Assessment Summary (Read-Only)</span>
            </h2>

            <p className="text-3xs text-text-secondary">
              Technical assessment, findings, and evidence are recorded by the assigned technician in the desktop workbench.
            </p>

            <div className="rounded-md bg-surface-secondary/60 p-3 border border-border-default space-y-2 text-xs">
              <div className="flex items-center justify-between font-semibold text-text-primary">
                <span>Lifecycle Stage: {svcCase.status}</span>
                {svcCase.disposition && (
                  <Badge variant="info">{svcCase.disposition}</Badge>
                )}
              </div>
              {svcCase.findings ? (
                <div>
                  <span className="block text-3xs font-semibold text-text-secondary">Findings</span>
                  <p className="text-text-primary whitespace-pre-wrap">{svcCase.findings}</p>
                </div>
              ) : (
                <p className="text-3xs text-text-secondary">No assessment findings saved yet.</p>
              )}
              {svcCase.evidence && (
                <div>
                  <span className="block text-3xs font-semibold text-text-secondary">Evidence</span>
                  <p className="text-text-primary whitespace-pre-wrap">{svcCase.evidence}</p>
                </div>
              )}
            </div>
          </div>

          <RmaReleaseExecutionPanel
            caseDto={caseDto}
            canRelease={canRelease}
            recipientReference={recipientReference}
            externalApprovalReference={externalApprovalReference}
            isReleasing={isReleasing}
            onRecipientChange={setRecipientReference}
            onApprovalChange={setExternalApprovalReference}
            onSubmitRelease={handleRelease}
          />

          <RmaHistoryPanel history={history} />
        </div>

        <div className="lg:col-span-4">
          <RmaPrintableReportCard caseDto={caseDto} serviceReport={serviceReport} />
        </div>
      </div>
    </div>
  );
};
