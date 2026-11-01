import React from "react";
import { Link } from "react-router-dom";
import { ArrowLeft, Clock, ShieldCheck } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const RmaIntake: React.FC = () => {
  return (
    <div className="max-w-2xl mx-auto space-y-4">
      <div className="flex items-center gap-3">
        <Link to="/rma" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Customer Product RMA Intake</h1>
          <p className="text-xs text-text-secondary">
            Milestone E — Authoritative Customer Warranty Case Registration
          </p>
        </div>
      </div>

      <div className="rounded-xl border border-border-default bg-surface-pure p-8 shadow-2xs text-center space-y-4">
        <div className="p-3 rounded-full bg-surface-secondary text-brand-primary w-12 h-12 flex items-center justify-center mx-auto">
          <Clock className="h-6 w-6" />
        </div>

        <div>
          <h2 className="text-sm font-bold text-text-primary">RMA Intake Endpoint Pending Monolith Implementation</h2>
          <p className="text-xs text-text-secondary max-w-md mx-auto mt-1 leading-relaxed">
            Case number allocation and intake condition records will be managed by `POST /api/v1/product-service-cases`. Simulated client-side submission has been removed.
          </p>
        </div>

        <div className="rounded-md bg-canvas border border-border-default p-3 text-left max-w-md mx-auto text-3xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldCheck className="h-3.5 w-3.5 text-brand-primary" />
            <span>Target Backend Contract:</span>
          </div>
          <p className="font-mono">POST /api/v1/product-service-cases (Accepts: customerName, contact, productModel, serialNumber, reportedFault)</p>
          <p className="font-mono">Returns: 201 Created with authoritative RMA case number and intake date</p>
        </div>

        <div className="pt-2">
          <Link to="/rma">
            <Button variant="outline" size="sm">
              Return to RMA Desk
            </Button>
          </Link>
        </div>
      </div>
    </div>
  );
};
