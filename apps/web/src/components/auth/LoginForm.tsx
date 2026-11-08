import React, { useState } from "react";
import { Lock, User, AlertCircle, LogIn } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { ApiError } from "../../lib/api-client";
import { Button } from "../ui/Button";
import { BrandLogo } from "../brand/BrandLogo";

export const LoginForm: React.FC = () => {
  const { login, isLoading } = useAuth();
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMsg(null);
    try {
      await login(username.trim(), password);
    } catch (err) {
      if (err instanceof ApiError) {
        setErrorMsg(err.problem.detail || err.problem.title || "Authentication failed.");
      } else {
        setErrorMsg("Unable to reach authentication service. Verify backend is running.");
      }
    }
  };

  return (
    <div className="min-h-screen bg-canvas flex items-center justify-center p-4">
      <div className="w-full max-w-md rounded-xl border border-border-default bg-surface-pure p-6 sm:p-8 shadow-xs">
        <div className="flex flex-col items-center text-center mb-6">
          <BrandLogo variant="auth" />
          <h1 className="text-base sm:text-lg font-bold text-text-primary leading-tight mt-3">
            Service Portal Authentication
          </h1>
          <p className="text-xs text-text-secondary mt-0.5">
            Role-Scoped Identity & Session Gateway
          </p>
        </div>

        {errorMsg && (
          <div
            role="alert"
            className="mb-4 flex items-start gap-2.5 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3 text-xs text-status-danger"
          >
            <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
            <div>{errorMsg}</div>
          </div>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label htmlFor="auth-username" className="block text-xs font-semibold text-text-primary mb-1">
              Operator Username
            </label>
            <div className="relative">
              <User className="absolute left-3 top-2.5 h-4 w-4 text-text-secondary" />
              <input
                id="auth-username"
                type="text"
                required
                autoComplete="username"
                placeholder="e.g. juan.employee"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white pl-9 pr-3 py-2 text-sm text-text-primary placeholder:text-text-secondary/60 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>

          <div>
            <label htmlFor="auth-password" className="block text-xs font-semibold text-text-primary mb-1">
              Account Password
            </label>
            <div className="relative">
              <Lock className="absolute left-3 top-2.5 h-4 w-4 text-text-secondary" />
              <input
                id="auth-password"
                type="password"
                required
                autoComplete="current-password"
                placeholder="••••••••••••"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white pl-9 pr-3 py-2 text-sm text-text-primary placeholder:text-text-secondary/60 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>
          </div>

          <Button
            type="submit"
            variant="primary"
            isLoading={isLoading}
            className="w-full mt-2 gap-2 bg-brand-primary hover:bg-brand-primary-hover text-white h-9 rounded-md cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
          >
            <LogIn className="h-4 w-4" />
            <span>Sign In to Service Portal</span>
          </Button>
        </form>

        <div className="mt-6 pt-4 border-t border-border-default text-3xs text-text-secondary text-center space-y-1">
          <p>SameSite=Strict HttpOnly session cookie · Anti-forgery CSRF verification</p>
          <p className="text-text-secondary/80">Authorized internal operations and client RMA intake only.</p>
        </div>
      </div>
    </div>
  );
};
