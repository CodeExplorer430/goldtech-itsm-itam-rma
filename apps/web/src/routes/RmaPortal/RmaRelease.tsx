import React from "react";
import { Link } from "react-router-dom";
import { ArrowLeft, Clock, FileText } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const RmaRelease: React.FC = () => {
  return (
    <div className="max-w-2xl mx-auto space-y-4">
      <div className="flex items-center gap-3">
        <Link to="/rma" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Product Service Return Release</h1>
          <p className="text-xs text-text-secondary">
            Milestone E — Authorized Customer Handover
          </p>
        </div>
      </div>

      <div className="rounded-xl border border-border-default bg-surface-pure p-8 shadow-2xs text-center space-y-4">
        <div className="p-3 rounded-full bg-surface-secondary text-brand-primary w-12 h-12 flex items-center justify-center mx-auto">
          <Clock className="h-6 w-6" />
        </div>

        <div>
          <h2 className="text-sm font-bold text-text-primary">Release Endpoint Pending Monolith Implementation</h2>
          <p className="text-xs text-text-secondary max-w-md mx-auto mt-1 leading-relaxed">
            Authorized release authorization will call POST /api/v1/product-service-cases/:id/release and generate external paper signature handover slips.
          </p>
        </div>

        <div className="rounded-md bg-canvas border border-border-default p-3 text-left max-w-md mx-auto text-3xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <FileText className="h-3.5 w-3.5 text-brand-primary" />
            <span>Target Backend Contract:</span>
          </div>
          <p className="font-mono">POST /api/v1/product-service-cases/&#123;id&#125;/release</p>
          <p className="font-mono">Precondition: Case must have status ReadyForRelease from WPF workbench</p>
        </div>

        <div className="pt-2">
          <Link to="/rma">
            <Button variant="outline" size="sm">
              Return to RMA Registry
            </Button>
          </Link>
        </div>
      </div>
    </div>
  );
};
