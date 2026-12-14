import React, { useEffect, useRef } from "react";
import { NavLink } from "react-router-dom";
import {
  LifeBuoy,
  PhoneCall,
  HardDrive,
  PackageCheck,
  BarChart3,
  FilePlus,
  QrCode,
  UserCog,
  Users,
  PanelLeftClose,
  PanelLeftOpen,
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
  collapsed?: boolean;
  onToggleCollapse?: () => void;
}

interface NavItemConfig {
  to: string;
  label: string;
  end?: boolean;
  icon: React.ComponentType<{ className?: string; "aria-hidden"?: boolean }>;
}

interface NavSectionConfig {
  heading: string;
  items: NavItemConfig[];
}

export const Sidebar: React.FC<SidebarProps> = ({
  isOpen = false,
  onClose,
  collapsed = false,
  onToggleCollapse,
}) => {
  const { isSupervisor, isTechnician, isAccountAdmin } = useAuth();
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

  const sections: NavSectionConfig[] = [
    {
      heading: "Support",
      items: [
        { to: "/", label: "Support Requests", end: true, icon: LifeBuoy },
        { to: "/tickets/new", label: "New Request", icon: FilePlus },
        ...(canAssistedIntake
          ? [{ to: "/manual-intake", label: "Record Request", icon: PhoneCall }]
          : []),
      ],
    },
    {
      heading: "Company Equipment",
      items: [
        { to: "/assets", label: "Equipment List", end: true, icon: HardDrive },
        { to: "/assets/labels", label: "QR Labels", icon: QrCode },
      ],
    },
    {
      heading: "Customer Product Service",
      items: [{ to: "/rma", label: "Customer Cases", end: true, icon: PackageCheck }],
    },
    {
      heading: "Summary",
      items: [{ to: "/reports", label: "Reports & Analytics", icon: BarChart3 }],
    },
    {
      heading: "Account",
      items: [
        { to: "/account", label: "My Account", icon: UserCog },
        ...(isAccountAdmin
          ? [{ to: "/accounts", label: "Account Administration", icon: Users }]
          : []),
      ],
    },
  ];

  const getNavItemClass =
    (isCollapsed: boolean) =>
    ({ isActive }: { isActive: boolean }) =>
      clsx(
        "group flex items-center rounded-md text-xs font-medium transition-[background-color,color,transform] duration-150 active:scale-[0.99] focus:outline-none focus:ring-2 focus:ring-focus-ring",
        isCollapsed ? "justify-center px-0 py-2.5" : "gap-2.5 px-3 py-2",
        isActive
          ? "active bg-brand-primary text-white font-semibold"
          : "text-text-primary hover:bg-surface-secondary"
      );

  const handleLinkClick = () => {
    onClose?.();
  };

  const renderNavContent = (isCollapsed: boolean) => (
    <nav
      className={clsx(
        "flex-1 overflow-y-auto overflow-x-hidden",
        isCollapsed ? "space-y-3" : "space-y-5"
      )}
      aria-label="Portal Navigation"
    >
      {sections.map((section, idx) => (
        <div key={section.heading}>
          {isCollapsed ? (
            idx > 0 && (
              <div
                className="mx-2 mb-3 border-t border-border-default"
                aria-hidden="true"
              />
            )
          ) : (
            <p className="px-3 text-3xs font-bold uppercase tracking-wider text-text-secondary mb-1.5 whitespace-nowrap">
              {section.heading}
            </p>
          )}
          <div className="space-y-0.5">
            {section.items.map((item) => {
              const Icon = item.icon;
              return (
                <NavLink
                  key={item.to}
                  to={item.to}
                  end={item.end}
                  title={item.label}
                  aria-label={item.label}
                  className={getNavItemClass(isCollapsed)}
                  onClick={handleLinkClick}
                >
                  <Icon
                    className="h-4 w-4 shrink-0 text-current opacity-85 group-[.active]:opacity-100"
                    aria-hidden={true}
                  />
                  {!isCollapsed && <span className="truncate">{item.label}</span>}
                </NavLink>
              );
            })}
          </div>
        </div>
      ))}
    </nav>
  );

  return (
    <>
      {/* Desktop Collapsible Sidebar */}
      <aside
        className={clsx(
          "hidden md:flex border-r border-border-default bg-surface-pure shrink-0 flex-col justify-between min-h-[calc(100vh-3.5rem)] transition-[width] duration-200",
          collapsed ? "w-16 p-2" : "w-60 p-3"
        )}
      >
        {renderNavContent(collapsed)}

        <div
          className={clsx(
            "pt-3 border-t border-border-default flex items-center gap-2",
            collapsed ? "justify-center" : "justify-between px-1"
          )}
        >
          {!collapsed && (
            <p className="text-3xs font-semibold text-text-secondary truncate">
              Goldtech Service Portal
            </p>
          )}
          <button
            type="button"
            onClick={onToggleCollapse}
            aria-expanded={!collapsed}
            aria-label={collapsed ? "Expand sidebar" : "Collapse sidebar"}
            title={collapsed ? "Expand sidebar" : "Collapse sidebar"}
            className="flex h-7 w-7 shrink-0 items-center justify-center rounded-md text-text-secondary hover:bg-surface-secondary hover:text-text-primary transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            {collapsed ? (
              <PanelLeftOpen className="h-4 w-4" aria-hidden="true" />
            ) : (
              <PanelLeftClose className="h-4 w-4" aria-hidden="true" />
            )}
          </button>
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
            className="drawer-backdrop-enter fixed inset-0 bg-black/50 backdrop-blur-2xs"
            onClick={onClose}
            aria-hidden="true"
          />

          {/* Drawer container */}
          <div
            ref={drawerRef}
            tabIndex={-1}
            className="drawer-panel-enter fixed inset-y-0 left-0 w-64 max-w-[80vw] bg-surface-pure border-r border-border-default p-4 shadow-xl flex flex-col justify-between z-10 focus:outline-none"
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
              {renderNavContent(false)}
            </div>

            <div className="pt-3 border-t border-border-default text-3xs text-text-secondary">
              <p className="font-semibold text-text-primary">Goldtech Service Portal</p>
            </div>
          </div>
        </div>
      )}
    </>
  );
};
