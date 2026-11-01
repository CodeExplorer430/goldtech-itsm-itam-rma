import React, { useState, useEffect } from "react";
import { Shield, Server, UserCheck } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { UserRole } from "../../lib/types";
import { checkApiHealth, HealthResponse } from "../../lib/api";

export const Header: React.FC = () => {
  const { session, activeRole, switchRole } = useAuth();
  const [health, setHealth] = useState<HealthResponse | null>(null);

  useEffect(() => {
    checkApiHealth()
      .then(setHealth)
      .catch(() => setHealth(null));
  }, []);

  const roles: { role: UserRole; label: string }[] = [
    { role: "Employee", label: "Employee" },
    { role: "Technician", label: "IT Technician" },
    { role: "AssetAdmin", label: "Asset Admin" },
    { role: "ServiceStaff", label: "RMA Officer" },
    { role: "Supervisor", label: "Supervisor" },
  ];

  return (
    <header className="sticky top-0 z-40 flex h-16 w-full items-center justify-between border-b border-slate-200 bg-white/95 px-6 backdrop-blur-xs">
      <div className="flex items-center gap-3">
        <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-slate-900 text-white font-bold text-lg shadow-xs">
          GT
        </div>
        <div>
          <span className="text-xs font-semibold tracking-wider text-slate-500 uppercase">
            Goldtech International Distributors
          </span>
          <h1 className="text-base font-bold text-slate-900 leading-tight">
            ITSM · ITAM · RMA Service Portal
          </h1>
        </div>
      </div>

      <div className="flex items-center gap-4">
        {/* API Health indicator */}
        <div className="hidden md:flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-medium border border-slate-200 bg-slate-50">
          <Server className="h-3.5 w-3.5 text-slate-500" />
          <span className="text-slate-600">API:</span>
          {health ? (
            <span className="text-emerald-700 font-semibold">{health.status} ({health.phase})</span>
          ) : (
            <span className="text-amber-700 font-medium">Standalone Mode</span>
          )}
        </div>

        {/* Role Switcher for RBAC review/testing */}
        <div className="flex items-center gap-2 border-l border-slate-200 pl-4">
          <Shield className="h-4 w-4 text-slate-400" />
          <label htmlFor="role-select" className="sr-only">Select Active Role</label>
          <select
            id="role-select"
            value={activeRole}
            onChange={(e) => switchRole(e.target.value as UserRole)}
            className="rounded-lg border border-slate-300 bg-white px-2.5 py-1 text-xs font-semibold text-slate-800 shadow-2xs hover:border-slate-400 focus:outline-none focus:ring-2 focus:ring-slate-900 cursor-pointer"
          >
            {roles.map((r) => (
              <option key={r.role} value={r.role}>
                Role: {r.label}
              </option>
            ))}
          </select>
        </div>

        {/* Active user badge */}
        <div className="hidden sm:flex items-center gap-2.5 pl-2">
          <div className="flex h-8 w-8 items-center justify-center rounded-full bg-slate-200 text-slate-700 text-xs font-bold">
            <UserCheck className="h-4 w-4" />
          </div>
          <div className="text-left text-xs">
            <p className="font-semibold text-slate-900 leading-none">{session.displayName}</p>
            <p className="text-slate-500 mt-0.5">{session.department}</p>
          </div>
        </div>
      </div>
    </header>
  );
};
