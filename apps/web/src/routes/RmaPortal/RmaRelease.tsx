import React, { useState } from "react";
import { useParams, useNavigate, Link } from "react-router-dom";
import { ArrowLeft, CheckCircle, Printer, FileText } from "lucide-react";
import { INITIAL_RMA_CASES } from "../../lib/dev-fixtures";
import { Button } from "../../components/ui/Button";
import { Alert } from "../../components/ui/Alert";

export const RmaRelease: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();

  const rmaCase = INITIAL_RMA_CASES.find((c) => c.id === id) || INITIAL_RMA_CASES[1];

  const [recipientName, setRecipientName] = useState(rmaCase.customerName);
  const [recipientIdType, setRecipientIdType] = useState("Company ID / Authorization Letter");
  const [releaseNotes, setReleaseNotes] = useState("Unit tested and verified operational prior to handover.");
  const [isReleased, setIsReleased] = useState(false);

  const handleConfirmRelease = (e: React.FormEvent) => {
    e.preventDefault();
    setIsReleased(true);
  };

  const handlePrint = () => {
    window.print();
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6">
      <div className="flex items-center justify-between print:hidden">
        <Link to="/rma" className="inline-flex items-center gap-2 text-sm font-medium text-slate-500 hover:text-slate-900">
          <ArrowLeft className="h-4 w-4" />
          <span>Back to RMA Cases</span>
        </Link>
        {isReleased && (
          <Button variant="primary" onClick={handlePrint} className="gap-2">
            <Printer className="h-4 w-4" />
            <span>Print Release Form</span>
          </Button>
        )}
      </div>

      <div className="rounded-2xl border border-slate-200 bg-white p-8 shadow-xs space-y-6">
        <div className="flex items-start justify-between border-b border-slate-100 pb-4">
          <div>
            <div className="text-xs font-semibold uppercase tracking-wider text-slate-500">
              Goldtech International Distributors, Inc.
            </div>
            <h1 className="text-2xl font-bold text-slate-900 mt-1">
              Customer Product Service Release Note
            </h1>
            <p className="text-sm font-mono text-slate-600 mt-0.5">
              RMA Case: {rmaCase.caseNumber}
            </p>
          </div>
          <FileText className="h-8 w-8 text-slate-400" />
        </div>

        {/* Product & Service Summary */}
        <div className="grid grid-cols-2 gap-4 rounded-xl bg-slate-50 p-4 text-xs">
          <div>
            <span className="text-slate-500">Product Model:</span>
            <p className="font-bold text-slate-900">{rmaCase.productModel}</p>
          </div>
          <div>
            <span className="text-slate-500">Serial Number:</span>
            <p className="font-mono font-bold text-slate-900">{rmaCase.productSerialNumber}</p>
          </div>
          <div>
            <span className="text-slate-500">Customer:</span>
            <p className="font-semibold text-slate-900">{rmaCase.customerName}</p>
          </div>
          <div>
            <span className="text-slate-500">Retailer / Channel:</span>
            <p className="font-semibold text-slate-900">{rmaCase.retailerName || "Direct"}</p>
          </div>
        </div>

        {isReleased ? (
          <div className="space-y-6">
            <Alert type="success" title="Product Release Completed">
              The service unit has been recorded as released to {recipientName}. Physical handover requires paper signatures below.
            </Alert>

            {/* External Physical Signature Slip (Constitution Invariant 4) */}
            <div className="rounded-xl border-2 border-dashed border-slate-300 p-6 space-y-6 bg-slate-50/50">
              <p className="text-xs text-slate-500 font-semibold uppercase tracking-wider text-center">
                Physical Handover & Verification Slip (Blank Signatures for External Audit)
              </p>

              <div className="grid grid-cols-2 gap-8 pt-8 text-xs text-center">
                <div className="border-t border-slate-400 pt-2">
                  <p className="font-semibold text-slate-800">{recipientName}</p>
                  <p className="text-slate-500">Receiving Client / Representative</p>
                  <p className="text-3xs text-slate-400 mt-1">Date: ________________________</p>
                </div>
                <div className="border-t border-slate-400 pt-2">
                  <p className="font-semibold text-slate-800">Goldtech Service Officer</p>
                  <p className="text-slate-500">Releasing Authorized Personnel</p>
                  <p className="text-3xs text-slate-400 mt-1">Date: ________________________</p>
                </div>
              </div>
            </div>

            <div className="flex justify-end gap-3 print:hidden">
              <Button variant="secondary" onClick={() => navigate("/rma")}>
                Return to RMA Registry
              </Button>
            </div>
          </div>
        ) : (
          <form onSubmit={handleConfirmRelease} className="space-y-4">
            <div>
              <label htmlFor="recipient-name" className="block text-sm font-semibold text-slate-800 mb-1">
                Recipient / Collecting Representative Name <span className="text-rose-500">*</span>
              </label>
              <input
                id="recipient-name"
                type="text"
                required
                value={recipientName}
                onChange={(e) => setRecipientName(e.target.value)}
                className="w-full rounded-xl border border-slate-300 px-4 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>

            <div>
              <label htmlFor="recipient-id-type" className="block text-sm font-semibold text-slate-800 mb-1">
                Presented Identification Type <span className="text-rose-500">*</span>
              </label>
              <input
                id="recipient-id-type"
                type="text"
                required
                value={recipientIdType}
                onChange={(e) => setRecipientIdType(e.target.value)}
                className="w-full rounded-xl border border-slate-300 px-4 py-2 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>

            <div>
              <label htmlFor="release-notes" className="block text-sm font-semibold text-slate-800 mb-1">
                Release Remarks
              </label>
              <textarea
                id="release-notes"
                rows={2}
                value={releaseNotes}
                onChange={(e) => setReleaseNotes(e.target.value)}
                className="w-full rounded-xl border border-slate-300 p-3 text-sm focus:outline-none focus:ring-1 focus:ring-slate-900"
              />
            </div>

            <div className="flex justify-end gap-3 pt-4 border-t border-slate-100">
              <Link to="/rma">
                <Button type="button" variant="outline">
                  Cancel
                </Button>
              </Link>
              <Button type="submit" variant="primary" className="gap-2">
                <CheckCircle className="h-4 w-4" />
                <span>Confirm Authorized Release</span>
              </Button>
            </div>
          </form>
        )}
      </div>
    </div>
  );
};
