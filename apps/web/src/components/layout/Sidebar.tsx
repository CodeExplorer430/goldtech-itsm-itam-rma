import React from "react";
import { NavLink } from "react-router-dom";
import {
  LifeBuoy,
  PhoneCall,
  HardDrive,
  PackageCheck,
  BarChart3,
  FilePlus,
  Clock,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import clsx from "clsx";

export const Sidebar: React.FC = () => {
  const { isSupervisor } = useAuth();

  const navItemClass = ({ isActive }: { isActive: boolean }) =>
    clsx(
      "flex items-center gap-2.5 px-3 py-2 rounded-md text-xs font-medium transition-colors",
      isActive
        ? "bg-brand-primary text-white shadow-2xs"
        : "text-text-primary hover:bg-surface-secondary"
    );

  return (
    <aside className="w-56 border-r border-border-default bg-surface-pure p-3 shrink-0 flex flex-col justify-between min-h-[calc(100vh-3.5rem)]">
      <nav className="space-y-5">
        {/* Helpdesk Section */}
        <div>
          <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5">
            Service Desk (Active Pilot)
          </p>
          <div className="space-y-0.5">
            <NavLink to="/" end className={navItemClass}>
              <LifeBuoy className="h-4 w-4 shrink-0" />
              <span>Ticket Queue</span>
            </NavLink>
            <NavLink to="/tickets/new" className={navItemClass}>
              <FilePlus className="h-4 w-4 shrink-0" />
              <span>New Request</span>
            </NavLink>
            {isSupervisor && (
              <NavLink to="/manual-intake" className={navItemClass}>
                <PhoneCall className="h-4 w-4 shrink-0" />
                <span>Assisted Intake</span>
              </NavLink>
            )}
          </div>
        </div>

        {/* Asset Management Section (Milestone C) */}
        <div>
          <div className="flex items-center justify-between px-3 mb-1.5">
            <span className="text-3xs font-bold uppercase tracking-wider text-text-secondary">
              IT Assets (ITAM)
            </span>
            <span className="text-3xs text-brand-gold bg-brand-gold-soft px-1.5 py-0.2 rounded font-semibold">
              M-C
            </span>
          </div>
          <div className="space-y-0.5">
            <NavLink to="/assets" end className={navItemClass}>
              <HardDrive className="h-4 w-4 shrink-0 text-text-secondary" />
              <span>Asset Registry</span>
            </NavLink>
            <NavLink to="/assets/labels" className={navItemClass}>
              <Clock className="h-4 w-4 shrink-0 text-text-secondary" />
              <span>QR Labels</span>
            </NavLink>
          </div>
        </div>

        {/* Customer RMA Section (Milestone E) */}
        <div>
          <div className="flex items-center justify-between px-3 mb-1.5">
            <span className="text-3xs font-bold uppercase tracking-wider text-text-secondary">
              Customer RMA
            </span>
            <span className="text-3xs text-brand-gold bg-brand-gold-soft px-1.5 py-0.2 rounded font-semibold">
              M-E
            </span>
          </div>
          <div className="space-y-0.5">
            <NavLink to="/rma" end className={navItemClass}>
              <PackageCheck className="h-4 w-4 shrink-0 text-text-secondary" />
              <span>RMA Case Desk</span>
            </NavLink>
          </div>
        </div>

        {/* Reports Section */}
        <div>
          <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5">
            Governance
          </p>
          <div className="space-y-0.5">
            <NavLink to="/reports" className={navItemClass}>
              <BarChart3 className="h-4 w-4 shrink-0" />
              <span>Operational Status</span>
            </NavLink>
          </div>
        </div>
      </nav>

      {/* Footer Info */}
      <div className="pt-3 border-t border-border-default px-2 text-3xs text-text-secondary">
        <p className="font-semibold text-text-primary">Academic Pilot Slice A–B</p>
        <p className="mt-0.5">Authority: ASP.NET Core API</p>
      </div>
    </aside>
  );
};
