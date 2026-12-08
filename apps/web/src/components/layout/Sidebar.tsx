import React, { useEffect } from "react";
import { NavLink } from "react-router-dom";
import {
  LifeBuoy,
  PhoneCall,
  HardDrive,
  PackageCheck,
  BarChart3,
  FilePlus,
  Clock,
  X,
} from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { BrandLogo } from "../brand/BrandLogo";
import clsx from "clsx";

interface SidebarProps {
  isOpen?: boolean;
  onClose?: () => void;
}

export const Sidebar: React.FC<SidebarProps> = ({
  isOpen = false,
  onClose,
}) => {
  const { isSupervisor } = useAuth();

  useEffect(() => {
    if (!isOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onClose?.();
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [isOpen, onClose]);

  const navItemClass = ({ isActive }: { isActive: boolean }) =>
    clsx(
      "flex items-center gap-2.5 px-3 py-2 rounded-md text-xs font-medium transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring",
      isActive
        ? "bg-brand-primary text-white shadow-2xs font-semibold"
        : "text-text-primary hover:bg-surface-secondary"
    );

  const handleLinkClick = () => {
    onClose?.();
  };

  const navContent = (
    <nav className="space-y-5 flex-1 overflow-y-auto" aria-label="Portal Navigation">
      {/* Helpdesk Section */}
      <div>
        <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5">
          Service Desk (Active Pilot)
        </p>
        <div className="space-y-0.5">
          <NavLink to="/" end className={navItemClass} onClick={handleLinkClick}>
            <LifeBuoy className="h-4 w-4 shrink-0" />
            <span>Ticket Queue</span>
          </NavLink>
          <NavLink to="/tickets/new" className={navItemClass} onClick={handleLinkClick}>
            <FilePlus className="h-4 w-4 shrink-0" />
            <span>New Request</span>
          </NavLink>
          {isSupervisor && (
            <NavLink to="/manual-intake" className={navItemClass} onClick={handleLinkClick}>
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
          <NavLink to="/assets" end className={navItemClass} onClick={handleLinkClick}>
            <HardDrive className="h-4 w-4 shrink-0 text-text-secondary" />
            <span>Asset Registry</span>
          </NavLink>
          <NavLink to="/assets/labels" className={navItemClass} onClick={handleLinkClick}>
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
          <NavLink to="/rma" end className={navItemClass} onClick={handleLinkClick}>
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
          <NavLink to="/reports" className={navItemClass} onClick={handleLinkClick}>
            <BarChart3 className="h-4 w-4 shrink-0" />
            <span>Operational Status</span>
          </NavLink>
        </div>
      </div>
    </nav>
  );

  return (
    <>
      {/* Desktop Static Sidebar */}
      <aside className="hidden md:flex w-56 border-r border-border-default bg-surface-pure p-3 shrink-0 flex-col justify-between min-h-[calc(100vh-3.5rem)]">
        {navContent}
        <div className="pt-3 border-t border-border-default px-2 text-3xs text-text-secondary">
          <p className="font-semibold text-text-primary">Academic Pilot Slice A–B</p>
          <p className="mt-0.5">Authority: ASP.NET Core API</p>
        </div>
      </aside>

      {/* Mobile Slide-Over Drawer */}
      {isOpen && (
        <div className="fixed inset-0 z-50 md:hidden" role="dialog" aria-modal="true">
          {/* Backdrop */}
          <div
            className="fixed inset-0 bg-text-primary/40 backdrop-blur-2xs transition-opacity"
            onClick={onClose}
            aria-hidden="true"
          />

          {/* Drawer container */}
          <div className="fixed inset-y-0 left-0 w-64 max-w-[80vw] bg-surface-pure border-r border-border-default p-4 shadow-xl flex flex-col justify-between z-10 animate-in slide-in-from-left duration-200">
            <div>
              <div className="flex items-center justify-between pb-3 mb-3 border-b border-border-default">
                <BrandLogo variant="sidebar" />
                <button
                  type="button"
                  onClick={onClose}
                  aria-label="Close navigation"
                  className="flex h-7 w-7 items-center justify-center rounded-md text-text-secondary hover:bg-surface-secondary focus:outline-none focus:ring-2 focus:ring-focus-ring cursor-pointer"
                >
                  <X className="h-4 w-4" />
                </button>
              </div>
              {navContent}
            </div>

            <div className="pt-3 border-t border-border-default text-3xs text-text-secondary">
              <p className="font-semibold text-text-primary">Academic Pilot Slice A–B</p>
              <p className="mt-0.5">Authority: ASP.NET Core API</p>
            </div>
          </div>
        </div>
      )}
    </>
  );
};
