import React, { useState, useEffect, useCallback } from "react";
import { Server, UserCheck, LogOut, Shield, Menu, X, Moon, Sun } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { useTheme } from "../../lib/theme-context";
import { checkApiHealth, HealthResponse } from "../../lib/api";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { BrandLogo } from "../brand/BrandLogo";

interface HeaderProps {
  onToggleMobileMenu?: () => void;
  isMobileMenuOpen?: boolean;
}

export const Header: React.FC<HeaderProps> = ({
  onToggleMobileMenu,
  isMobileMenuOpen = false,
}) => {
  const { session, logout, isSupervisor, isTechnician } = useAuth();
  const { theme, toggleTheme } = useTheme();
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [isCheckingHealth, setIsCheckingHealth] = useState(true);

  const probeHealth = useCallback(() => {
    setIsCheckingHealth(true);
    return checkApiHealth()
      .then((res) => setHealth(res))
      .catch(() => setHealth(null))
      .finally(() => setIsCheckingHealth(false));
  }, []);

  useEffect(() => {
    void probeHealth();
  }, [probeHealth, session?.id]);

  // Retry every 5s when unreachable (e.g. cold-start wake), otherwise refresh every 30s.
  useAutoRefresh(probeHealth, {
    intervalMs: health ? 30000 : 5000,
    enabled: !isCheckingHealth,
  });

  const themeToggleLabel =
    theme === "dark" ? "Switch to light mode" : "Switch to dark mode";

  const statusDotClass = health
    ? "bg-status-success"
    : isCheckingHealth
      ? "bg-text-secondary/60 animate-pulse"
      : "bg-status-warning";

  return (
    <header className="sticky top-0 z-40 flex h-14 w-full items-center justify-between border-b border-border-default bg-surface-pure/95 px-4 sm:px-6 backdrop-blur-xs">
      <div className="flex items-center gap-2 sm:gap-3">
        {onToggleMobileMenu && (
          <button
            type="button"
            onClick={onToggleMobileMenu}
            aria-label={isMobileMenuOpen ? "Close navigation menu" : "Open navigation menu"}
            aria-expanded={isMobileMenuOpen}
            className="md:hidden flex items-center justify-center h-8 w-8 rounded-md text-text-primary hover:bg-surface-secondary focus:outline-none focus:ring-2 focus:ring-focus-ring cursor-pointer"
          >
            {isMobileMenuOpen ? <X className="h-5 w-5" /> : <Menu className="h-5 w-5" />}
          </button>
        )}
        <BrandLogo variant="header" />
      </div>

      <div className="flex items-center gap-2 sm:gap-3">
        {/* Backend health probe (auto-retries on wake; click to re-check) */}
        <button
          type="button"
          onClick={() => void probeHealth()}
          title="Re-check API status"
          aria-label="Re-check API status"
          className="hidden lg:flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-medium border border-border-default bg-surface-secondary hover:bg-surface-hover transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
        >
          <span
            className={`h-2 w-2 rounded-full shrink-0 ${statusDotClass}`}
            aria-hidden="true"
          />
          <Server className="h-3 w-3 text-text-secondary" aria-hidden="true" />
          <span className="text-text-secondary">API:</span>
          {health ? (
            <span className="text-status-success font-semibold">{health.status}</span>
          ) : isCheckingHealth ? (
            <span className="text-text-secondary font-medium">Checking...</span>
          ) : (
            <span className="text-status-warning font-medium">Unreachable</span>
          )}
        </button>

        {/* Theme toggle */}
        <button
          type="button"
          onClick={toggleTheme}
          aria-label={themeToggleLabel}
          title={themeToggleLabel}
          className="flex h-8 w-8 items-center justify-center rounded-md border border-border-default bg-surface-pure text-text-secondary hover:bg-surface-secondary hover:text-text-primary transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
        >
          {theme === "dark" ? (
            <Sun className="h-4 w-4" aria-hidden="true" />
          ) : (
            <Moon className="h-4 w-4" aria-hidden="true" />
          )}
        </button>

        {/* Authenticated identity & roles */}
        {session && (
          <div className="flex items-center gap-2 sm:gap-3 border-l border-border-default pl-2.5 sm:pl-3.5">
            <div className="flex items-center gap-2">
              <div className="flex h-7 w-7 items-center justify-center rounded-full bg-surface-secondary text-brand-primary text-xs font-bold shrink-0">
                <UserCheck className="h-3.5 w-3.5" aria-hidden="true" />
              </div>
              <div className="text-left text-xs hidden sm:block">
                <p className="font-semibold text-text-primary leading-none">
                  {session.username || `ID: ${session.id.slice(0, 8)}`}
                </p>
                <div className="flex items-center gap-1 mt-0.5">
                  <Shield className="h-2.5 w-2.5 text-text-secondary" aria-hidden="true" />
                  <span className="text-3xs text-text-secondary truncate max-w-[140px]">
                    {session.roles && session.roles.length > 0 ? session.roles.join(", ") : "Requester"}
                    {isSupervisor && " (Supervisor)"}
                    {isTechnician && !isSupervisor && " (Technician)"}
                  </span>
                </div>
              </div>
            </div>

            <button
              type="button"
              onClick={() => logout()}
              title="Sign Out"
              aria-label="Sign Out"
              className="flex items-center gap-1 text-xs text-text-secondary hover:text-status-danger px-2 py-1 rounded-md hover:bg-surface-secondary transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              <LogOut className="h-3.5 w-3.5" aria-hidden="true" />
              <span className="hidden md:inline">Sign Out</span>
            </button>
          </div>
        )}
      </div>
    </header>
  );
};
