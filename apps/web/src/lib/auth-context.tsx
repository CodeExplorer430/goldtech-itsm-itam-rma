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
  isAuthenticated: boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [session, setSession] = useState<UserSession | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(true);

  const checkSession = useCallback(async () => {
    try {
      const res = await apiClient<{ id: string; username: string; roles: string[] }>("/api/v1/auth/me");
      setSession(res.data);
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
      const meRes = await apiClient<{ id: string; username: string; roles: string[] }>("/api/v1/auth/me");
      setSession(meRes.data);
    } finally {
      setIsLoading(false);
    }
  };

  const logout = async () => {
    try {
      await apiClient("/api/v1/auth/logout", {
        method: "POST",
      });
    } catch {
      // Even if network error occurs, clear client state
    } finally {
      setSession(null);
      clearCachedCsrf();
    }
  };

  const isSupervisor = Boolean(session?.roles?.includes("Supervisor"));
  const isTechnician = Boolean(session?.roles?.includes("Technician"));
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
