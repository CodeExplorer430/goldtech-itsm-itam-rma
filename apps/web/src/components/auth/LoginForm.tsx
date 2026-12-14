import React, { useState } from "react";
import { Link, useInRouterContext } from "react-router-dom";
import { Lock, User, AlertCircle, AlertTriangle, LogIn, LogOut, ShieldCheck, Building2, Moon, Sun } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { useTheme } from "../../lib/theme-context";
import { ApiError } from "../../lib/api-client";
import { Button } from "../ui/Button";
import { BrandLogo } from "../brand/BrandLogo";

export const LoginForm: React.FC = () => {
  const {
    login,
    logout,
    retryLogout,
    isLoading,
    logoutPending = false,
    logoutWarning = null,
    isRetryingLogout = false,
  } = useAuth();
  const { theme, toggleTheme } = useTheme();
  const inRouter = useInRouterContext();
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleRetrySignOut = () => {
    setErrorMsg(null);
    const fn = retryLogout ?? logout;
    void fn().catch(() => {
      // Fail-closed logout reports revocation status via auth context warning state.
    });
  };

  const themeToggleLabel =
    theme === "dark" ? "Switch to light mode" : "Switch to dark mode";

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
    <div className="relative isolate min-h-screen overflow-hidden bg-[#081b30] flex items-center justify-center p-4 sm:p-6 lg:p-10">
      {/* Full-bleed architectural HQ hero backdrop + deep Goldtech navy scrim */}
      <div className="auth-hero-bg absolute inset-0 -z-20" aria-hidden="true" />
      <div
        className="absolute inset-0 -z-10 bg-gradient-to-br from-[#07192d]/88 via-[#0d2d4e]/80 to-[#061322]/92"
        aria-hidden="true"
      />

      {/* Top-right theme switcher */}
      <div className="absolute top-4 right-4 sm:top-6 sm:right-6 z-20">
        <button
          type="button"
          onClick={toggleTheme}
          aria-label={themeToggleLabel}
          title={themeToggleLabel}
          className="flex h-9 w-9 items-center justify-center rounded-lg border border-white/20 bg-surface-pure/90 text-text-primary hover:bg-surface-pure transition-colors cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
        >
          {theme === "dark" ? (
            <Sun className="h-4 w-4" aria-hidden="true" />
          ) : (
            <Moon className="h-4 w-4" aria-hidden="true" />
          )}
        </button>
      </div>

      <div className="relative z-10 w-full max-w-6xl grid items-center gap-8 lg:grid-cols-[minmax(0,1.1fr)_minmax(380px,460px)] lg:gap-12">
        {/* Left architectural context column on desktop */}
        <section className="auth-hero-copy hidden lg:flex flex-col justify-between text-white pr-4">
          <div>
            <div className="brand-logo-surface inline-flex items-center rounded-xl bg-white/95 px-4 py-2.5 shadow-sm ring-1 ring-white/30">
              <BrandLogo variant="auth" />
            </div>
            <p className="mt-8 text-4xl font-semibold tracking-[-0.03em] leading-[1.08] text-balance text-white">
              One accountable service record across every Goldtech operation.
            </p>
            <p className="mt-4 max-w-[48ch] text-sm leading-6 text-[#d5e7f8]">
              Sign in to manage employee support requests, company equipment custody and QR labels, and customer product service cases.
            </p>
          </div>

          <div className="mt-10 pt-6 border-t border-white/15 space-y-3 text-xs text-[#cfe4f7]">
            <p className="flex items-center gap-2.5">
              <Building2 className="h-4 w-4 shrink-0 text-[#d8ba68]" aria-hidden="true" />
              <span>Goldtech International Distributors, Inc. · Headquarters Operations</span>
            </p>
            <p className="flex items-center gap-2.5">
              <ShieldCheck className="h-4 w-4 shrink-0 text-[#d8ba68]" aria-hidden="true" />
              <span>Authorized staff only</span>
            </p>
          </div>
        </section>

        {/* Right elevated sign-in card */}
        <div className="auth-card-enter mx-auto w-full max-w-md rounded-2xl bg-surface-pure/96 backdrop-blur-md p-6 sm:p-8 shadow-[0_24px_60px_rgba(4,16,30,0.45)] border border-border-default/60">
          <div className="flex flex-col items-center text-center mb-6">
            <div className="lg:hidden brand-logo-surface inline-flex items-center rounded-xl bg-white/95 px-4 py-2.5 shadow-sm ring-1 ring-white/30">
              <BrandLogo variant="auth" />
            </div>
            <h1 className="text-lg sm:text-xl font-bold text-text-primary leading-tight mt-3 lg:mt-0">
              Sign in
            </h1>
            <p className="text-xs text-text-secondary mt-1">
              Goldtech Service Portal
            </p>
          </div>

          {(logoutPending || logoutWarning) && (
            <div
              role="alert"
              className="alert-enter mb-4 space-y-2.5 rounded-lg border border-status-warning/40 bg-status-warning/10 p-3 text-xs text-text-primary"
            >
              <div className="flex items-start gap-2.5">
                <AlertTriangle className="h-4 w-4 shrink-0 mt-0.5 text-status-warning" aria-hidden="true" />
                <div className="space-y-1">
                  <p className="font-semibold text-text-primary">
                    Server sign-out confirmation pending
                  </p>
                  <p className="text-text-secondary">
                    {logoutWarning ||
                      "Signed out on this browser, but server revocation of the previous session cookie could not be confirmed. Retry sign-out once connected, or sign in again to replace the session."}
                  </p>
                </div>
              </div>
              <div className="flex justify-end">
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={handleRetrySignOut}
                  isLoading={isRetryingLogout}
                  disabled={isLoading || isRetryingLogout}
                  className="gap-1.5 text-xs"
                >
                  <LogOut className="h-3.5 w-3.5" aria-hidden="true" />
                  <span>Retry Sign Out</span>
                </Button>
              </div>
            </div>
          )}

          {errorMsg && (
            <div
              role="alert"
              className="alert-enter mb-4 flex items-start gap-2.5 rounded-lg border border-tint-danger-border bg-tint-danger-bg p-3 text-xs text-tint-danger-text"
            >
              <AlertCircle className="h-4 w-4 shrink-0 mt-0.5 text-status-danger" aria-hidden="true" />
              <div>{errorMsg}</div>
            </div>
          )}

          <form onSubmit={handleSubmit} className="space-y-4">
            <div>
              <label htmlFor="auth-username" className="block text-xs font-semibold text-text-primary mb-1">
                Username
              </label>
              <div className="relative">
                <User className="absolute left-3 top-2.5 h-4 w-4 text-text-secondary" aria-hidden="true" />
                <input
                  id="auth-username"
                  type="text"
                  required
                  autoComplete="username"
                  placeholder="Enter your username"
                  value={username}
                  onChange={(e) => setUsername(e.target.value)}
                  className="w-full rounded-lg border border-border-default bg-canvas pl-9 pr-3 py-2 text-sm text-text-primary placeholder:text-text-secondary/70 transition-[border-color,box-shadow] duration-150 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                />
              </div>
            </div>

            <div>
              <label htmlFor="auth-password" className="block text-xs font-semibold text-text-primary mb-1">
                Password
              </label>
              <div className="relative">
                <Lock className="absolute left-3 top-2.5 h-4 w-4 text-text-secondary" aria-hidden="true" />
                <input
                  id="auth-password"
                  type="password"
                  required
                  autoComplete="current-password"
                  placeholder="••••••••••••"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  className="w-full rounded-lg border border-border-default bg-canvas pl-9 pr-3 py-2 text-sm text-text-primary placeholder:text-text-secondary/70 transition-[border-color,box-shadow] duration-150 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                />
              </div>
            </div>

            <Button
              type="submit"
              variant="primary"
              isLoading={isLoading}
              className="w-full mt-2 gap-2 bg-brand-primary hover:bg-brand-primary-hover text-white h-10 rounded-lg cursor-pointer focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              <LogIn className="h-4 w-4" aria-hidden="true" />
              <span>Sign in</span>
            </Button>
          </form>

          <div className="mt-4 flex items-center justify-between gap-2 text-xs">
            {inRouter ? (
              <>
                <Link
                  to="/forgot-password"
                  className="font-medium text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
                >
                  Forgot password?
                </Link>
                <Link
                  to="/activate"
                  className="font-medium text-text-secondary hover:text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
                >
                  Activate account
                </Link>
              </>
            ) : (
              <>
                <a
                  href="/forgot-password"
                  className="font-medium text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
                >
                  Forgot password?
                </a>
                <a
                  href="/activate"
                  className="font-medium text-text-secondary hover:text-brand-primary hover:underline focus:outline-none focus:ring-2 focus:ring-focus-ring rounded px-1"
                >
                  Activate account
                </a>
              </>
            )}
          </div>

          <div className="mt-5 pt-4 border-t border-border-default text-3xs text-text-secondary text-center">
            <p>Authorized staff only.</p>
          </div>
        </div>
      </div>
    </div>
  );
};
