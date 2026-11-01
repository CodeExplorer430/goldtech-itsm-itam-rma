import React, { createContext, useContext, useState, useEffect } from "react";
import { UserRole, UserSession } from "./types";
import { SEED_USERS } from "./dev-fixtures";

interface AuthContextValue {
  session: UserSession;
  activeRole: UserRole;
  switchRole: (role: UserRole) => void;
  canAdminAssets: boolean;
  canManageRma: boolean;
  canEnterManualIntake: boolean;
  canResolveTickets: boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [activeRole, setActiveRole] = useState<UserRole>("Employee");
  const [session, setSession] = useState<UserSession>(SEED_USERS.employee);

  useEffect(() => {
    switch (activeRole) {
      case "Employee":
        setSession(SEED_USERS.employee);
        break;
      case "Technician":
        setSession(SEED_USERS.technician);
        break;
      case "AssetAdmin":
        setSession(SEED_USERS.assetAdmin);
        break;
      case "ServiceStaff":
        setSession(SEED_USERS.serviceStaff);
        break;
      case "Supervisor":
        setSession(SEED_USERS.supervisor);
        break;
    }
  }, [activeRole]);

  const canAdminAssets = activeRole === "AssetAdmin" || activeRole === "Supervisor";
  const canManageRma = activeRole === "ServiceStaff" || activeRole === "Supervisor";
  const canEnterManualIntake = activeRole === "Technician" || activeRole === "AssetAdmin" || activeRole === "Supervisor";
  const canResolveTickets = activeRole === "Technician" || activeRole === "Supervisor";

  return (
    <AuthContext.Provider
      value={{
        session,
        activeRole,
        switchRole: setActiveRole,
        canAdminAssets,
        canManageRma,
        canEnterManualIntake,
        canResolveTickets,
      }}
    >
      {children}
    </AuthContext.Provider>
  );
};

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error("useAuth must be used within AuthProvider");
  return ctx;
}
