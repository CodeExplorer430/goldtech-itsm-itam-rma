import React from "react";
import { Link } from "react-router-dom";
import { ArrowLeft, Clock, ShieldAlert } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const AssetCreate: React.FC = () => {
  return (
    <div className="max-w-2xl mx-auto space-y-4">
      <div className="flex items-center gap-3">
        <Link to="/assets" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Register Internal IT Asset</h1>
          <p className="text-xs text-text-secondary">
            Milestone C — Authoritative Service Tag Issuance
          </p>
        </div>
      </div>

      <div className="rounded-xl border border-border-default bg-surface-pure p-8 shadow-2xs text-center space-y-4">
        <div className="p-3 rounded-full bg-surface-secondary text-brand-primary w-12 h-12 flex items-center justify-center mx-auto">
          <Clock className="h-6 w-6" />
        </div>
        <div>
          <h2 className="text-sm font-bold text-text-primary">Server-Authoritative Endpoint Pending</h2>
          <p className="text-xs text-text-secondary max-w-md mx-auto mt-1 leading-relaxed">
            Per repository invariants, service tag identifiers and opaque QR tokens must be server-generated and transactionally verified in PostgreSQL. Client-side random generation and simulated writes have been disabled.
          </p>
        </div>

        <div className="rounded-md bg-canvas border border-border-default p-3 text-left max-w-md mx-auto text-3xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldAlert className="h-3.5 w-3.5 text-status-warning" />
            <span>Target Backend Contract:</span>
          </div>
          <p className="font-mono">POST /api/v1/assets (Accepts: makeModel, serialNumber, department, location)</p>
          <p className="font-mono">Returns: 201 Created with server-assigned serviceTag and opaqueToken</p>
        </div>

        <div className="pt-2">
          <Link to="/assets">
            <Button variant="outline" size="sm">
              Return to Asset Overview
            </Button>
          </Link>
        </div>
      </div>
    </div>
  );
};
