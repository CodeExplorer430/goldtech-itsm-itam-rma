import React, { createContext, useContext, useState, useEffect, useCallback } from "react";
import { UserSession } from "./types";
import { advanceAuthSessionEpoch, setOnUnauthorizedCallback } from "./api-client";
import {
  LOGOUT_PENDING_RESTORE_WARNING,
  performExplicitLogin,
  performFailClosedLogout,
  performInitialSessionCheck,
  readLogoutPending,
  subscribeCrossTabAuth,
} from "./auth-session-storage";

export interface AuthContextValue {
  session: UserSession | null;
  isLoading: boolean;
  logoutPending?: boolean;
  logoutWarning?: string | null;
  isRetryingLogout?: boolean;
  login: (username: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  retryLogout?: () => Promise<void>;
  isSupervisor: boolean;
  isTechnician: boolean;
  isRequester: boolean;
  isAssetAdmin: boolean;
  isServiceStaff: boolean;
  isAuthenticated: boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [session, setSession] = useState<UserSession | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [logoutPending, setLogoutPending] = useState<boolean>(() => readLogoutPending());
  const [logoutWarning, setLogoutWarning] = useState<string | null>(() =>
    readLogoutPending() ? LOGOUT_PENDING_RESTORE_WARNING : null
  );
  const [isRetryingLogout, setIsRetryingLogout] = useState<boolean>(false);

  const checkSession = useCallback(async () => {
    try {
      await performInitialSessionCheck({
        onLogoutPendingBlocked: (warning) => {
          setSession(null);
          setLogoutPending(true);
          setLogoutWarning(warning);
        },
        onAuthenticated: (me) => {
          setLogoutPending(false);
          setLogoutWarning(null);
          setSession((prev) => ({
            id: me.id,
            roles: me.roles,
            username: prev?.username,
          }));
        },
        onUnauthenticated: () => {
          setSession(null);
        },
      });
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    setOnUnauthorizedCallback(() => {
      advanceAuthSessionEpoch({ abortInFlight: true });
      setSession(null);
    });

    const unsubscribeCrossTab = subscribeCrossTabAuth({
      onRemoteLogout: (pending) => {
        advanceAuthSessionEpoch({ abortInFlight: true });
        setSession(null);
        setIsLoading(false);
        if (pending) {
          setLogoutPending(true);
          setLogoutWarning(LOGOUT_PENDING_RESTORE_WARNING);
        }
      },
      onRemoteLogoutConfirmed: () => {
        setLogoutPending(false);
        setLogoutWarning(null);
      },
    });

    void checkSession();

    return () => {
      setOnUnauthorizedCallback(null);
      unsubscribeCrossTab();
    };
  }, [checkSession]);

  const login = useCallback(async (username: string, password: string) => {
    setIsLoading(true);
    try {
      await performExplicitLogin(username, password, {
        onLogoutPendingCleared: () => {
          setLogoutPending(false);
          setLogoutWarning(null);
        },
        onAuthenticated: (nextSession) => {
          setSession(nextSession);
        },
      });
    } finally {
      setIsLoading(false);
    }
  }, []);

  const logout = useCallback(async () => {
    setIsRetryingLogout(true);
    try {
      await performFailClosedLogout({
        onImmediateLocalSignOut: () => {
          setSession(null);
          setIsLoading(false);
          setLogoutPending(true);
        },
        onRevocationConfirmed: () => {
          setLogoutPending(false);
          setLogoutWarning(null);
        },
        onRevocationUnconfirmed: (warning) => {
          setLogoutPending(true);
          setLogoutWarning(warning);
        },
      });
    } finally {
      setIsRetryingLogout(false);
    }
  }, []);

  const isSupervisor = Boolean(session?.roles?.includes("Supervisor"));
  const isTechnician = Boolean(session?.roles?.includes("Technician"));
  const isRequester = Boolean(session?.roles?.includes("Requester"));
  const isAssetAdmin = Boolean(session?.roles?.includes("AssetAdmin"));
  const isServiceStaff = Boolean(session?.roles?.includes("ServiceStaff"));
  const isAuthenticated = session !== null;

  return (
    <AuthContext.Provider
      value={{
        session,
        isLoading,
        logoutPending,
        logoutWarning,
        isRetryingLogout,
        login,
        logout,
        retryLogout: logout,
        isSupervisor,
        isTechnician,
        isRequester,
        isAssetAdmin,
        isServiceStaff,
        isAuthenticated,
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
