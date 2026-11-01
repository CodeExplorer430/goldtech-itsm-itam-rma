import React, { useState, useEffect } from "react";
import { Server, UserCheck, LogOut, Shield } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { checkApiHealth, HealthResponse } from "../../lib/api";

export const Header: React.FC = () => {
  const { session, logout, isSupervisor, isTechnician } = useAuth();
  const [health, setHealth] = useState<HealthResponse | null>(null);

  useEffect(() => {
    checkApiHealth()
      .then(setHealth)
      .catch(() => setHealth(null));
  }, []);

  return (
    <header className="sticky top-0 z-40 flex h-14 w-full items-center justify-between border-b border-border-default bg-surface-pure/95 px-6 backdrop-blur-xs">
      <div className="flex items-center gap-3">
        <div className="flex h-8 w-8 items-center justify-center rounded-md bg-brand-primary text-white font-bold text-sm shadow-2xs">
          GT
        </div>
        <div>
          <span className="text-3xs font-semibold tracking-wider text-text-secondary uppercase">
            Goldtech International Distributors
          </span>
          <h1 className="text-sm font-bold text-text-primary leading-tight">
            ITSM · ITAM · RMA Service Portal
          </h1>
        </div>
      </div>

      <div className="flex items-center gap-4">
        {/* Backend health probe */}
        <div className="hidden md:flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-medium border border-border-default bg-surface-secondary">
          <Server className="h-3 w-3 text-text-secondary" />
          <span className="text-text-secondary">API:</span>
          {health ? (
            <span className="text-status-success font-semibold">{health.status}</span>
          ) : (
            <span className="text-status-warning font-medium">Unreachable</span>
          )}
        </div>

        {/* Authenticated identity & roles */}
        {session && (
          <div className="flex items-center gap-3 border-l border-border-default pl-4">
            <div className="flex items-center gap-2">
              <div className="flex h-7 w-7 items-center justify-center rounded-full bg-surface-secondary text-brand-primary text-xs font-bold">
                <UserCheck className="h-3.5 w-3.5" />
              </div>
              <div className="text-left text-xs">
                <p className="font-semibold text-text-primary leading-none">{session.username || `ID: ${session.id.slice(0, 8)}`}</p>
                <div className="flex items-center gap-1 mt-0.5">
                  <Shield className="h-2.5 w-2.5 text-text-secondary" />
                  <span className="text-3xs text-text-secondary">
                    {session.roles && session.roles.length > 0 ? session.roles.join(", ") : "Requester"}
                    {isSupervisor && " (Supervisor Privileges)"}
                    {isTechnician && !isSupervisor && " (Technician)"}
                  </span>
                </div>
              </div>
            </div>

            <button
              onClick={() => logout()}
              title="Sign Out"
              className="flex items-center gap-1 text-xs text-text-secondary hover:text-status-danger px-2 py-1 rounded-md hover:bg-surface-secondary transition-colors cursor-pointer"
            >
              <LogOut className="h-3.5 w-3.5" />
              <span className="hidden sm:inline">Sign Out</span>
            </button>
          </div>
        )}
      </div>
    </header>
  );
};
