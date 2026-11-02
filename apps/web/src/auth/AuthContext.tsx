import { createContext, type ReactNode, useContext, useMemo, useState } from "react";
import { prototypeAccounts, type PrototypeUser } from "./prototypeAccounts";

type AuthContextValue = {
  user: PrototypeUser | null;
  login: (username: string, accessKey: string) => PrototypeUser | null;
  logout: () => void;
};

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children, initialUser = null }: { children: ReactNode; initialUser?: PrototypeUser | null }) {
  const [user, setUser] = useState<PrototypeUser | null>(initialUser);

  const value = useMemo<AuthContextValue>(() => ({
    user,
    login(username, accessKey) {
      const normalizedUsername = username.trim().toLowerCase();
      const account = prototypeAccounts.find((candidate) => candidate.username === normalizedUsername && candidate.accessKey === accessKey);
      if (!account) return null;

      const { accessKey: _accessKey, ...sessionUser } = account;
      void _accessKey;
      setUser(sessionUser);
      return sessionUser;
    },
    logout() {
      setUser(null);
    },
  }), [user]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const context = useContext(AuthContext);
  if (!context) throw new Error("useAuth must be used within AuthProvider");
  return context;
}
