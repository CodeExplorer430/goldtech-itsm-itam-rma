import React from "react";
import { Link } from "react-router-dom";
import { PackageCheck, Clock, ShieldAlert, PlusCircle } from "lucide-react";
import { Button } from "../../components/ui/Button";

export const RmaList: React.FC = () => {
  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <h1 className="text-xl font-bold text-text-primary">Customer Product Service & RMA</h1>
            <span className="text-3xs text-brand-gold bg-brand-gold-soft px-2 py-0.5 rounded-full font-bold">
              Milestone E — Backend Contract Pending
            </span>
          </div>
          <p className="text-xs text-text-secondary mt-0.5">
            External customer and retailer warranty servicing desk.
          </p>
        </div>
        <Link to="/rma/new">
          <Button variant="primary" size="sm" className="gap-1.5 bg-brand-primary">
            <PlusCircle className="h-3.5 w-3.5" />
            <span>New RMA Intake</span>
          </Button>
        </Link>
      </div>

      <div className="rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs space-y-4">
        <div className="flex items-start gap-3">
          <div className="p-2 rounded-lg bg-surface-secondary text-brand-primary">
            <Clock className="h-5 w-5" />
          </div>
          <div className="space-y-1">
            <h2 className="text-sm font-bold text-text-primary">RMA Monolith Module Scheduled</h2>
            <p className="text-xs text-text-secondary leading-relaxed">
              Customer-owned equipment servicing is legally and logically separated from company-owned assets. API routes for customer RMA intake (`POST /api/v1/product-service-cases`) and return authorization are scheduled for Milestone E following technician desktop workbench verification.
            </p>
          </div>
        </div>

        <div className="rounded-md bg-canvas border border-border-default p-3 text-xs space-y-1.5">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldAlert className="h-4 w-4 text-brand-primary" />
            <span>Domain Boundary Invariants:</span>
          </div>
          <p className="text-3xs text-text-secondary">
            1. Web owns client intake receipt and return release documentation.<br />
            2. WPF desktop workbench owns technical diagnosis and component repair history.<br />
            3. Customer serial numbers never cross-contaminate internal IT asset service tags.
          </p>
        </div>
      </div>
    </div>
  );
};
