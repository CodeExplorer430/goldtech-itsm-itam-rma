import React from "react";
import { NavLink } from "react-router-dom";
import {
  LifeBuoy,
  PhoneCall,
  HardDrive,
  PackageCheck,
  BarChart3,
  FilePlus,
  QrCode,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import clsx from "clsx";

export const Sidebar: React.FC = () => {
  const { canAdminAssets, canManageRma, canEnterManualIntake } = useAuth();

  const navItemClass = ({ isActive }: { isActive: boolean }) =>
    clsx(
      "flex items-center gap-3 px-3.5 py-2.5 rounded-xl text-sm font-medium transition-colors",
      isActive
        ? "bg-slate-900 text-white shadow-xs"
        : "text-slate-600 hover:bg-slate-100 hover:text-slate-900"
    );

  return (
    <aside className="w-64 border-r border-slate-200 bg-white p-4 shrink-0 flex flex-col justify-between min-h-[calc(100vh-4rem)]">
      <nav className="space-y-6">
        {/* Helpdesk Section */}
        <div>
          <p className="px-3 text-xs font-semibold uppercase tracking-wider text-slate-600 mb-2">
            Service Desk
          </p>
          <div className="space-y-1">
            <NavLink to="/" end className={navItemClass}>
              <LifeBuoy className="h-4 w-4" />
              <span>My Requests</span>
            </NavLink>
            <NavLink to="/tickets/new" className={navItemClass}>
              <FilePlus className="h-4 w-4" />
              <span>Submit Ticket</span>
            </NavLink>
            {canEnterManualIntake && (
              <NavLink to="/manual-intake" className={navItemClass}>
                <PhoneCall className="h-4 w-4" />
                <span>Assisted Intake</span>
              </NavLink>
            )}
          </div>
        </div>

        {/* Asset Management Section */}
        {canAdminAssets && (
          <div>
            <p className="px-3 text-xs font-semibold uppercase tracking-wider text-slate-600 mb-2">
              IT Assets (ITAM)
            </p>
            <div className="space-y-1">
              <NavLink to="/assets" end className={navItemClass}>
                <HardDrive className="h-4 w-4" />
                <span>Asset Inventory</span>
              </NavLink>
              <NavLink to="/assets/new" className={navItemClass}>
                <FilePlus className="h-4 w-4" />
                <span>Register Asset</span>
              </NavLink>
              <NavLink to="/assets/labels" className={navItemClass}>
                <QrCode className="h-4 w-4" />
                <span>Print QR Labels</span>
              </NavLink>
            </div>
          </div>
        )}

        {/* Customer RMA Section */}
        {canManageRma && (
          <div>
            <p className="px-3 text-xs font-semibold uppercase tracking-wider text-slate-600 mb-2">
              Customer RMA
            </p>
            <div className="space-y-1">
              <NavLink to="/rma" end className={navItemClass}>
                <PackageCheck className="h-4 w-4" />
                <span>RMA Cases</span>
              </NavLink>
              <NavLink to="/rma/new" className={navItemClass}>
                <FilePlus className="h-4 w-4" />
                <span>RMA Intake</span>
              </NavLink>
            </div>
          </div>
        )}

        {/* Reports Section */}
        <div>
          <p className="px-3 text-xs font-semibold uppercase tracking-wider text-slate-600 mb-2">
            Governance
          </p>
          <div className="space-y-1">
            <NavLink to="/reports" className={navItemClass}>
              <BarChart3 className="h-4 w-4" />
              <span>Operational Status</span>
            </NavLink>
          </div>
        </div>
      </nav>

      {/* Footer Info */}
      <div className="pt-4 border-t border-slate-100 px-3 text-xs text-slate-600">
        <p className="font-semibold text-slate-700">Goldtech Pilot v1.0</p>
        <p className="mt-1">Server authority: ASP.NET Core</p>
      </div>
    </aside>
  );
};
