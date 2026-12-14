import React, { useState, useEffect, useCallback } from "react";
import { Link, useInRouterContext } from "react-router-dom";
import { Server, UserCheck, LogOut, Shield, Menu, X, Moon, Sun } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { useTheme } from "../../lib/theme-context";
import { checkApiHealth, HealthResponse } from "../../lib/api";
import { getLastApiSuccessAt, subscribeApiReachability } from "../../lib/api-client";
import { useAutoRefresh } from "../../lib/use-auto-refresh";
import { BrandLogo } from "../brand/BrandLogo";

export const RECENT_TRAFFIC_GRACE_MS = 45_000;
export const HEALTHY_POLL_INTERVAL_MS = 60_000;
export const RECOVERY_POLL_INTERVAL_MS = 15_000;

export interface ApiHealthTrackerState {
  health: HealthResponse | null;
  failureCount: number;
  lastReachableAt: number | null;
}

const LIVE_TRAFFIC_HEALTH: HealthResponse = {
  status: "Online",
};

export function createInitialHealthState(
  lastApiSuccessAt: number | null,
  now = Date.now()
): ApiHealthTrackerState {
  if (lastApiSuccessAt !== null && now - lastApiSuccessAt <= RECENT_TRAFFIC_GRACE_MS) {
    return {
      health: LIVE_TRAFFIC_HEALTH,
      failureCount: 0,
      lastReachableAt: lastApiSuccessAt,
    };
  }
  return {
    health: null,
    failureCount: 0,
    lastReachableAt: lastApiSuccessAt,
  };
}

export function applyLiveTrafficSuccess(
  state: ApiHealthTrackerState,
  timestamp: number
): ApiHealthTrackerState {
  return {
    health: state.health ?? LIVE_TRAFFIC_HEALTH,
    failureCount: 0,
    lastReachableAt: timestamp,
  };
}

export function applyHealthProbeSuccess(
  _state: ApiHealthTrackerState,
  res: HealthResponse,
  now = Date.now()
): ApiHealthTrackerState {
  return {
    health: res,
    failureCount: 0,
    lastReachableAt: now,
  };
}

export function applyHealthProbeFailure(
  state: ApiHealthTrackerState,
  now = Date.now()
): ApiHealthTrackerState {
  const nextFailureCount = state.failureCount + 1;
  const trafficIsStale =
    state.lastReachableAt === null || now - state.lastReachableAt > RECENT_TRAFFIC_GRACE_MS;

  if (nextFailureCount >= 2 && trafficIsStale) {
    return {
      health: null,
      failureCount: nextFailureCount,
      lastReachableAt: state.lastReachableAt,
    };
  }

  return {
    health: state.health,
    failureCount: nextFailureCount,
    lastReachableAt: state.lastReachableAt,
  };
}

export function formatHealthDisplayStatus(health: HealthResponse): string {
  return health.status === "up" || health.status === "Online" ? "Online" : health.status;
}

interface HeaderProps {
  onToggleMobileMenu?: () => void;
  isMobileMenuOpen?: boolean;
  initialHealthState?: ApiHealthTrackerState;
}

export const Header: React.FC<HeaderProps> = ({
  onToggleMobileMenu,
  isMobileMenuOpen = false,
  initialHealthState,
}) => {
  const { session, logout, isSupervisor, isTechnician } = useAuth();
  const { theme, toggleTheme } = useTheme();
  const inRouter = useInRouterContext();
  const [healthState, setHealthState] = useState<ApiHealthTrackerState>(
    () => initialHealthState ?? createInitialHealthState(getLastApiSuccessAt())
  );
  const [isProbeInFlight, setIsProbeInFlight] = useState(false);

  const probeHealth = useCallback(() => {
    setIsProbeInFlight(true);
    return checkApiHealth()
      .then((res) => {
        setHealthState((prev) => applyHealthProbeSuccess(prev, res, Date.now()));
      })
      .catch(() => {
        setHealthState((prev) => applyHealthProbeFailure(prev, Date.now()));
      })
      .finally(() => {
        setIsProbeInFlight(false);
      });
  }, []);

  useEffect(() => {
    const unsubscribe = subscribeApiReachability((ts) => {
      setHealthState((prev) => applyLiveTrafficSuccess(prev, ts));
    });
    return unsubscribe;
  }, []);

  useEffect(() => {
    void probeHealth();
  }, [probeHealth, session?.id]);

  // Poll every 60s when healthy, or 15s when recovering (within Render health rate budget).
  useAutoRefresh(probeHealth, {
    intervalMs: healthState.health ? HEALTHY_POLL_INTERVAL_MS : RECOVERY_POLL_INTERVAL_MS,
    enabled: !isProbeInFlight,
  });

  const themeToggleLabel =
    theme === "dark" ? "Switch to light mode" : "Switch to dark mode";

  const { health, failureCount } = healthState;
  const isUnreachable = !health && !isProbeInFlight && failureCount >= 2;
  const isChecking = !health && !isUnreachable;

  const statusDotClass = health
    ? "bg-status-success"
    : isChecking
      ? "bg-text-secondary/60 animate-pulse"
      : "bg-status-warning";

  return (
    <header className="sticky top-0 z-40 flex h-16 w-full items-center justify-between border-b border-border-default bg-surface-pure/95 px-4 sm:px-6 backdrop-blur-xs">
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
        {/* Backend health probe (informed by live API traffic; click to re-check) */}
        <button
          type="button"
          onClick={() => void probeHealth()}
          title="Re-check API status"
          aria-label="Re-check API status"
          className="hidden md:flex items-center gap-1.5 px-2.5 py-1 rounded-full text-xs font-medium border border-border-default bg-surface-secondary hover:bg-surface-hover transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
        >
          <span
            className={`h-2 w-2 rounded-full shrink-0 ${statusDotClass}`}
            aria-hidden="true"
          />
          <Server className="h-3 w-3 text-text-secondary" aria-hidden="true" />
          <span className="text-text-secondary">API:</span>
          {health ? (
            <span className="text-status-success font-semibold">
              {formatHealthDisplayStatus(health)}
            </span>
          ) : isChecking ? (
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

        {/* Authenticated identity & roles (links to My Account) */}
        {session && (
          <div className="flex items-center gap-2 sm:gap-3 border-l border-border-default pl-2.5 sm:pl-3.5">
            {inRouter ? (
              <Link
                to="/account"
                title="My Account & Security"
                aria-label="My Account"
                className="flex items-center gap-2 rounded-md px-1.5 py-1 hover:bg-surface-secondary transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
              >
                <div className="flex h-7 w-7 items-center justify-center rounded-full bg-surface-secondary text-brand-primary text-xs font-bold shrink-0">
                  <UserCheck className="h-3.5 w-3.5" aria-hidden="true" />
                </div>
                <div className="text-left text-xs hidden sm:block">
                  <p className="font-semibold text-text-primary leading-none">
                    {session.displayName || session.username || `ID: ${session.id.slice(0, 8)}`}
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
              </Link>
            ) : (
              <a
                href="/account"
                title="My Account & Security"
                aria-label="My Account"
                className="flex items-center gap-2 rounded-md px-1.5 py-1 hover:bg-surface-secondary transition-colors focus:outline-none focus:ring-2 focus:ring-focus-ring"
              >
                <div className="flex h-7 w-7 items-center justify-center rounded-full bg-surface-secondary text-brand-primary text-xs font-bold shrink-0">
                  <UserCheck className="h-3.5 w-3.5" aria-hidden="true" />
                </div>
                <div className="text-left text-xs hidden sm:block">
                  <p className="font-semibold text-text-primary leading-none">
                    {session.displayName || session.username || `ID: ${session.id.slice(0, 8)}`}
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
              </a>
            )}

            <button
              type="button"
              onClick={() => {
                void logout().catch(() => {
                  // Fail-closed logout handles revocation failures without unhandled rejections.
                });
              }}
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
