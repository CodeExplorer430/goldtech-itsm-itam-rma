import React from "react";
import { Link } from "react-router-dom";
import { HardDrive, QrCode, Clock, Info } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const AssetList: React.FC = () => {
  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-xl font-bold text-text-primary">IT Asset Administration (ITAM)</h1>
            <span className="text-3xs text-brand-gold bg-brand-gold-soft px-2 py-0.5 rounded-full font-bold">
              Milestone C — Backend Contract Pending
            </span>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            Company-owned equipment registry, unique service tag allocation, and hardware custody.
          </p>
        </div>
        <div className="flex items-center gap-2">
          <Link to="/assets/labels">
            <Button variant="outline" size="sm" className="gap-1.5">
              <QrCode className="h-3.5 w-3.5" />
              <span>Label Preview</span>
            </Button>
          </Link>
          <Link to="/assets/new">
            <Button variant="primary" size="sm" className="gap-1.5 bg-brand-primary">
              <HardDrive className="h-3.5 w-3.5" />
              <span>Register Equipment</span>
            </Button>
          </Link>
        </div>
      </div>

      {/* Transparent Integration Status Notice */}
      <div className="rounded-lg border border-border-default bg-surface-pure p-6 shadow-2xs space-y-4">
        <div className="flex items-start gap-3">
          <div className="p-2 rounded-lg bg-surface-secondary text-brand-primary">
            <Clock className="h-5 w-5" />
          </div>
          <div className="space-y-1">
            <h2 className="text-sm font-bold text-text-primary">Asset Management Monolith Route Scheduled</h2>
            <p className="text-xs text-text-secondary leading-relaxed">
              In accordance with project architecture policies, client applications do not invent local mock databases or generate client-side random IDs. Authoritative asset endpoints (`POST /api/v1/assets`, `GET /api/v1/assets`) are scheduled for backend Milestone C following ticket pilot review.
            </p>
          </div>
        </div>

        <div className="rounded-md bg-canvas p-3 border border-border-default text-xs space-y-2">
          <div className="flex items-center gap-2 font-semibold text-text-primary">
            <Info className="h-4 w-4 text-brand-primary" />
            <span>Prerequisites for Milestone C Integration:</span>
          </div>
          <ul className="list-disc list-inside text-3xs text-text-secondary space-y-1 font-mono">
            <li>Codex migration: internal asset schema and immutable custody audit tables</li>
            <li>API Contract: server-authoritative service tag generator and opaque QR token mapping</li>
            <li>PostgreSQL trigger: immutability check on service tag reassignments</li>
          </ul>
        </div>
      </div>
    </div>
  );
};
