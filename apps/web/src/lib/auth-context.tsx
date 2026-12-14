import React, { createContext, useContext, useState, useEffect, useCallback, useRef } from "react";
import { UserSession } from "./types";
import { advanceAuthSessionEpoch, setOnUnauthorizedCallback } from "./api-client";
import {
  LOGOUT_PENDING_RESTORE_WARNING,
  LogoutEndpoint,
  completeLocalSignOutAfterRevocation,
  mapMeToUserSession,
  performExplicitLogin,
  performFailClosedLogout,
  performInitialSessionCheck,
  readLogoutPending,
  readLogoutPendingEndpoint,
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
  logoutAll?: () => Promise<void>;
  clearLocalSession?: () => void;
  updateReauthenticatedAt?: (reauthenticatedAt: string) => void;
  retryLogout?: () => Promise<void>;
  isSupervisor: boolean;
  isTechnician: boolean;
  isRequester: boolean;
  isAssetAdmin: boolean;
  isServiceStaff: boolean;
  isAccountAdmin: boolean;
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
  const pendingLogoutEndpointRef = useRef<LogoutEndpoint>(readLogoutPendingEndpoint());

  const checkSession = useCallback(async () => {
    try {
      await performInitialSessionCheck({
        onLogoutPendingBlocked: (warning) => {
          pendingLogoutEndpointRef.current = readLogoutPendingEndpoint();
          setSession(null);
          setLogoutPending(true);
          setLogoutWarning(warning);
        },
        onAuthenticated: (me) => {
          pendingLogoutEndpointRef.current = "/api/v1/auth/logout";
          setLogoutPending(false);
          setLogoutWarning(null);
          setSession((prev) => mapMeToUserSession(me, prev?.username));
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
          pendingLogoutEndpointRef.current = readLogoutPendingEndpoint();
          setLogoutPending(true);
          setLogoutWarning(LOGOUT_PENDING_RESTORE_WARNING);
        }
      },
      onRemoteLogoutConfirmed: () => {
        pendingLogoutEndpointRef.current = "/api/v1/auth/logout";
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
          pendingLogoutEndpointRef.current = "/api/v1/auth/logout";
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

  const executeLogout = useCallback(async (endpoint: LogoutEndpoint) => {
    pendingLogoutEndpointRef.current = endpoint;
    setIsRetryingLogout(true);
    try {
      await performFailClosedLogout(
        {
          onImmediateLocalSignOut: () => {
            setSession(null);
            setIsLoading(false);
            setLogoutPending(true);
          },
          onRevocationConfirmed: () => {
            pendingLogoutEndpointRef.current = "/api/v1/auth/logout";
            setLogoutPending(false);
            setLogoutWarning(null);
          },
          onRevocationUnconfirmed: (warning) => {
            setLogoutPending(true);
            setLogoutWarning(warning);
          },
        },
        {},
        { endpoint }
      );
    } finally {
      setIsRetryingLogout(false);
    }
  }, []);

  const logout = useCallback(() => executeLogout("/api/v1/auth/logout"), [executeLogout]);
  const logoutAll = useCallback(() => executeLogout("/api/v1/auth/logout-all"), [executeLogout]);
  const retryLogout = useCallback(
    () => executeLogout(pendingLogoutEndpointRef.current),
    [executeLogout]
  );

  const clearLocalSession = useCallback(() => {
    completeLocalSignOutAfterRevocation();
    pendingLogoutEndpointRef.current = "/api/v1/auth/logout";
    setSession(null);
    setIsLoading(false);
    setLogoutPending(false);
    setLogoutWarning(null);
  }, []);

  const updateReauthenticatedAt = useCallback((reauthenticatedAt: string) => {
    setSession((prev) => (prev ? { ...prev, reauthenticatedAt } : prev));
  }, []);

  const isSupervisor = Boolean(session?.roles?.includes("Supervisor"));
  const isTechnician = Boolean(session?.roles?.includes("Technician"));
  const isRequester = Boolean(session?.roles?.includes("Requester"));
  const isAssetAdmin = Boolean(session?.roles?.includes("AssetAdmin"));
  const isServiceStaff = Boolean(session?.roles?.includes("ServiceStaff"));
  const isAccountAdmin = Boolean(session?.roles?.includes("AccountAdmin"));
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
        logoutAll,
        clearLocalSession,
        updateReauthenticatedAt,
        retryLogout,
        isSupervisor,
        isTechnician,
        isRequester,
        isAssetAdmin,
        isServiceStaff,
        isAccountAdmin,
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
