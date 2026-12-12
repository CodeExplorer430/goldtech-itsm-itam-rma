import React from "react";
import { CheckCircle2, Clock, ShieldCheck } from "lucide-react";
import {
  CaseDto,
  ProductServiceEvent,
  ProductServiceStatus,
  ServiceReport,
} from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const RmaStatusBadge: React.FC<{ status: ProductServiceStatus }> = ({
  status,
}) => {
  switch (status) {
    case "Received":
      return <Badge variant="info">Received</Badge>;
    case "Assigned":
      return <Badge variant="warning">Assigned</Badge>;
    case "Assessing":
      return <Badge variant="warning">Assessing</Badge>;
    case "Assessed":
      return <Badge variant="success">Assessed</Badge>;
    case "Released":
      return <Badge variant="neutral">Released</Badge>;
    default:
      return <Badge variant="default">{status}</Badge>;
  }
};

export const RmaReleaseExecutionPanel: React.FC<{
  caseDto: CaseDto;
  canRelease: boolean;
  recipientReference: string;
  externalApprovalReference: string;
  isReleasing: boolean;
  onRecipientChange: (v: string) => void;
  onApprovalChange: (v: string) => void;
  onSubmitRelease: (e: React.FormEvent) => void;
}> = ({
  caseDto,
  canRelease,
  recipientReference,
  externalApprovalReference,
  isReleasing,
  onRecipientChange,
  onApprovalChange,
  onSubmitRelease,
}) => {
  const { case: svcCase, rma } = caseDto;

  return (
    <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3 print:hidden">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        <ShieldCheck className="h-3.5 w-3.5" />
        <span>Customer Return Release</span>
      </h2>

      {svcCase.status === "Released" ? (
        <div className="rounded-md bg-surface-secondary p-3 text-xs text-text-primary space-y-1">
          <div className="flex items-center gap-2 font-semibold text-status-success">
            <CheckCircle2 className="h-4 w-4" />
            <span>Product Released</span>
          </div>
          <div>
            Recipient Reference:{" "}
            <strong className="font-mono">{rma.recipientReference || "—"}</strong>
          </div>
          <div>
            External Approval Reference:{" "}
            <strong className="font-mono">{rma.externalApprovalReference || "—"}</strong>
          </div>
          {rma.releasedAt && (
            <div className="text-3xs text-text-secondary">
              Released At: {new Date(rma.releasedAt).toLocaleString()}
            </div>
          )}
        </div>
      ) : canRelease ? (
        <form onSubmit={onSubmitRelease} className="space-y-3">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label
                htmlFor="recipient-reference-input"
                className="block text-3xs font-semibold text-text-primary mb-1"
              >
                Recipient Reference <span className="text-status-danger">*</span>
              </label>
              <input
                id="recipient-reference-input"
                type="text"
                required
                maxLength={200}
                placeholder="e.g. Maria Santos (ID-0912)"
                value={recipientReference}
                onChange={(e) => onRecipientChange(e.target.value)}
                className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>

            <div>
              <label
                htmlFor="external-approval-input"
                className="block text-3xs font-semibold text-text-primary mb-1"
              >
                External Approval Reference{" "}
                <span className="text-status-danger">*</span>
              </label>
              <input
                id="external-approval-input"
                type="text"
                required
                maxLength={200}
                placeholder="e.g. AUTH-SLIP-2026-0412"
                value={externalApprovalReference}
                onChange={(e) => onApprovalChange(e.target.value)}
                className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs font-mono text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>

          <div className="flex items-center justify-end gap-2 pt-2">
            <Button
              type="submit"
              variant="primary"
              size="sm"
              isLoading={isReleasing}
              className="gap-1.5 bg-brand-primary"
            >
              <CheckCircle2 className="h-3.5 w-3.5" />
              <span>Record Product Release</span>
            </Button>
          </div>
        </form>
      ) : (
        <p className="text-xs text-text-secondary">
          {svcCase.status !== "Assessed"
            ? `Case must be in Assessed status before release (current status: ${svcCase.status}).`
            : "ServiceStaff role is required to release assessed RMA cases."}
        </p>
      )}
    </div>
  );
};

export const RmaHistoryPanel: React.FC<{ history: ProductServiceEvent[] }> = ({
  history,
}) => (
  <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
    <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
      <Clock className="h-3.5 w-3.5" />
      <span>Service Activity Log ({history.length})</span>
    </h2>
    {history.length === 0 ? (
      <p className="text-3xs text-text-secondary">No service events recorded yet.</p>
    ) : (
      <div className="space-y-2 border-l-2 border-border-default pl-3 ml-1.5">
        {history.map((ev) => (
          <div key={ev.id} className="text-xs space-y-0.5">
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-semibold text-brand-primary">{ev.action}</span>
              <Badge variant="neutral">{ev.status}</Badge>
              <span className="font-mono text-3xs text-text-secondary">
                {new Date(ev.at).toLocaleString()}
              </span>
            </div>
            {ev.detail && (
              <p className="text-3xs text-text-primary bg-canvas p-1.5 rounded border border-border-default">
                {ev.detail}
              </p>
            )}
          </div>
        ))}
      </div>
    )}
  </div>
);

export const RmaPrintableReportCard: React.FC<{
  caseDto: CaseDto;
  serviceReport: ServiceReport | null;
}> = ({ caseDto, serviceReport }) => {
  const { case: svcCase, product, rma } = caseDto;

  return (
    <div className="rounded-xl border-2 border-border-default bg-surface-pure p-5 space-y-4 print:bg-white print:text-black print:border-black print:shadow-none">
      <div className="border-b border-border-default pb-3 print:border-black text-center space-y-1">
        <span className="text-3xs font-black tracking-widest text-brand-primary uppercase block">
          Goldtech International Distributors
        </span>
        <span className="text-3xs text-text-secondary uppercase tracking-wider block">
          Product Service &amp; Return Report
        </span>
        {serviceReport?.isDraft && (
          <Badge variant="warning">Draft Report (Not Final)</Badge>
        )}
      </div>

      <div className="space-y-2 text-xs">
        <div>
          <span className="block text-3xs text-text-secondary">RMA Reference</span>
          <span className="font-mono font-bold text-text-primary">{rma.reference}</span>
        </div>
        <div>
          <span className="block text-3xs text-text-secondary">Case Number &amp; Status</span>
          <span className="font-semibold text-text-primary">
            #{svcCase.number} &bull; {svcCase.status}
          </span>
        </div>
        <div>
          <span className="block text-3xs text-text-secondary">Customer Reference</span>
          <span className="font-semibold text-text-primary">{product.customerReference}</span>
        </div>
        <div>
          <span className="block text-3xs text-text-secondary">Product Model</span>
          <span className="text-text-primary">{product.model}</span>
        </div>
        <div>
          <span className="block text-3xs text-text-secondary">Serial Number</span>
          <span className="font-mono text-3xs text-text-primary">{product.serialNumber}</span>
        </div>
        {svcCase.disposition && (
          <div>
            <span className="block text-3xs text-text-secondary">Disposition</span>
            <span className="text-text-primary">{svcCase.disposition}</span>
          </div>
        )}
        {rma.externalApprovalReference && (
          <div>
            <span className="block text-3xs text-text-secondary">
              Recorded External Approval Ref
            </span>
            <span className="font-mono text-3xs text-text-primary">
              {rma.externalApprovalReference}
            </span>
          </div>
        )}
      </div>

      {/* Physical Signature Lines Outside System */}
      <div className="border-t border-border-default pt-5 print:border-black space-y-4">
        <div className="text-3xs text-text-secondary text-center leading-tight">
          Physical signatures and external release authorizations are recorded on paper outside this application.
        </div>

        <div className="pt-8 border-b border-border-default print:border-black text-center">
          <span className="text-3xs text-text-secondary block">
            Recipient Physical Signature {serviceReport?.physicalSignature || ""}
          </span>
        </div>

        <div className="pt-8 border-b border-border-default print:border-black text-center">
          <span className="text-3xs text-text-secondary block">
            External Approval Signature {serviceReport?.approvalSignature || ""}
          </span>
        </div>

        <div className="grid grid-cols-2 gap-2 text-3xs text-text-secondary pt-1">
          <div>Printed Name: _____________</div>
          <div>Date: ____________________</div>
        </div>
      </div>
    </div>
  );
};
