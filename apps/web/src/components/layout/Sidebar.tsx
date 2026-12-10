import React, { useEffect, useRef } from "react";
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

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

interface SidebarProps {
  isOpen?: boolean;
  onClose?: () => void;
}

export const Sidebar: React.FC<SidebarProps> = ({
  isOpen = false,
  onClose,
}) => {
  const { isSupervisor, isTechnician } = useAuth();
  const canAssistedIntake = isSupervisor || isTechnician;
  const drawerRef = useRef<HTMLDivElement>(null);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    if (!isOpen) return;

    const mediaQuery =
      typeof window.matchMedia === "function"
        ? window.matchMedia("(min-width: 768px)")
        : null;
    if (mediaQuery?.matches) {
      onCloseRef.current?.();
      return;
    }

    const previouslyFocused = document.activeElement as HTMLElement | null;
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";

    const handleMediaChange = (e: MediaQueryListEvent) => {
      if (e.matches) {
        onCloseRef.current?.();
      }
    };
    mediaQuery?.addEventListener("change", handleMediaChange);

    const focusTimer = window.setTimeout(() => {
      const container = drawerRef.current;
      if (!container) return;
      const focusables = container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR);
      if (focusables.length > 0) {
        focusables[0].focus();
      } else {
        container.focus();
      }
    }, 0);

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        onCloseRef.current?.();
        return;
      }
      if (e.key !== "Tab") return;

      const container = drawerRef.current;
      if (!container) return;
      const focusables = Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR));
      if (focusables.length === 0) {
        e.preventDefault();
        return;
      }
      const active = document.activeElement as HTMLElement | null;
      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      if (!active || !container.contains(active)) {
        e.preventDefault();
        (e.shiftKey ? last : first).focus();
        return;
      }
      if (e.shiftKey && (active === first || active === container)) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && (active === last || active === container)) {
        e.preventDefault();
        first.focus();
      }
    };

    document.addEventListener("keydown", handleKeyDown);
    return () => {
      window.clearTimeout(focusTimer);
      mediaQuery?.removeEventListener("change", handleMediaChange);
      document.removeEventListener("keydown", handleKeyDown);
      document.body.style.overflow = previousOverflow;
      if (
        previouslyFocused &&
        typeof previouslyFocused.focus === "function" &&
        document.contains(previouslyFocused)
      ) {
        previouslyFocused.focus();
      }
    };
  }, [isOpen]);

  const navItemClass = ({ isActive }: { isActive: boolean }) =>
    clsx(
      "group flex items-center gap-2.5 px-3 py-2 rounded-md text-xs font-medium transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring",
      isActive
        ? "active bg-brand-primary text-white shadow-2xs font-semibold"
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
          {canAssistedIntake && (
            <NavLink to="/manual-intake" className={navItemClass} onClick={handleLinkClick}>
              <PhoneCall className="h-4 w-4 shrink-0" />
              <span>Assisted Intake</span>
            </NavLink>
          )}
        </div>
      </div>

      {/* Asset Management Section */}
      <div>
        <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5">
          IT Assets (ITAM)
        </p>
        <div className="space-y-0.5">
          <NavLink to="/assets" end className={navItemClass} onClick={handleLinkClick}>
            <HardDrive className="h-4 w-4 shrink-0 text-current opacity-75 group-[.active]:opacity-100" />
            <span>Asset Registry</span>
          </NavLink>
          <NavLink to="/assets/labels" className={navItemClass} onClick={handleLinkClick}>
            <Clock className="h-4 w-4 shrink-0 text-current opacity-75 group-[.active]:opacity-100" />
            <span>QR Labels</span>
          </NavLink>
        </div>
      </div>

      {/* Customer RMA Section */}
      <div>
        <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5">
          Customer RMA
        </p>
        <div className="space-y-0.5">
          <NavLink to="/rma" end className={navItemClass} onClick={handleLinkClick}>
            <PackageCheck className="h-4 w-4 shrink-0 text-current opacity-75 group-[.active]:opacity-100" />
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
        <div
          className="fixed inset-0 z-50 md:hidden"
          role="dialog"
          aria-modal="true"
          aria-label="Navigation menu"
        >
          {/* Backdrop */}
          <div
            className="fixed inset-0 bg-text-primary/40 backdrop-blur-2xs transition-opacity"
            onClick={onClose}
            aria-hidden="true"
          />

          {/* Drawer container */}
          <div
            ref={drawerRef}
            tabIndex={-1}
            className="fixed inset-y-0 left-0 w-64 max-w-[80vw] bg-surface-pure border-r border-border-default p-4 shadow-xl flex flex-col justify-between z-10 animate-in slide-in-from-left duration-200 focus:outline-none"
          >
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
