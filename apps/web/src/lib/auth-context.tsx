import React, { createContext, useContext, useState, useEffect, useCallback } from "react";
import { UserSession } from "./types";
import { apiClient, clearCachedCsrf, fetchCsrfToken, setOnUnauthorizedCallback } from "./api-client";

interface AuthContextValue {
  session: UserSession | null;
  isLoading: boolean;
  login: (username: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
  isSupervisor: boolean;
  isTechnician: boolean;
  isRequester: boolean;
  isAssetAdmin: boolean;
  isServiceStaff: boolean;
  isAuthenticated: boolean;
}

interface MeResponse {
  id: string;
  roles: string[];
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [session, setSession] = useState<UserSession | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(true);

  const checkSession = useCallback(async () => {
    try {
      const res = await apiClient<MeResponse>("/api/v1/auth/me");
      setSession(prev => ({
        id: res.data.id,
        roles: res.data.roles,
        username: prev?.username,
      }));
      await fetchCsrfToken();
    } catch {
      setSession(null);
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    setOnUnauthorizedCallback(() => {
      setSession(null);
      clearCachedCsrf();
    });
    checkSession();
  }, [checkSession]);

  const login = async (username: string, password: string) => {
    setIsLoading(true);
    try {
      // Step 1: POST /api/v1/auth/login with cookies
      await apiClient<{ expiresAt: string }>("/api/v1/auth/login", {
        method: "POST",
        body: JSON.stringify({ username, password, useCookies: true }),
        skipCsrf: true, // Login endpoint initializes session cookie
      });

      // Step 2: Retrieve anti-forgery token with new session cookie
      await fetchCsrfToken();

      // Step 3: Fetch current authenticated identity
      const meRes = await apiClient<MeResponse>("/api/v1/auth/me");
      setSession({
        id: meRes.data.id,
        roles: meRes.data.roles,
        username,
      });
    } finally {
      setIsLoading(false);
    }
  };

  const logout = async () => {
    setIsLoading(true);
    try {
      await apiClient("/api/v1/auth/logout", {
        method: "POST",
      });
      setSession(null);
      clearCachedCsrf();
    } finally {
      setIsLoading(false);
    }
  };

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
        login,
        logout,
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
