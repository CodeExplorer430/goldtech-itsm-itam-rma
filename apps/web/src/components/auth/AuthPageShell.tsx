import React from "react";
import { Building2, Moon, ShieldCheck, Sun } from "lucide-react";
import { useTheme } from "../../lib/theme-context";
import { BrandLogo } from "../brand/BrandLogo";

interface AuthPageShellProps {
  title: string;
  subtitle: string;
  asideHeading?: string;
  asideBody?: string;
  children: React.ReactNode;
}

export const AuthPageShell: React.FC<AuthPageShellProps> = ({
  title,
  subtitle,
  asideHeading = "Workplace account recovery and activation.",
  asideBody = "Goldtech Service Portal uses administrator-verified one-time codes without automated email or SMS links.",
  children,
}) => {
  const { theme, toggleTheme } = useTheme();
  const themeToggleLabel =
    theme === "dark" ? "Switch to light mode" : "Switch to dark mode";

  return (
    <div className="relative isolate min-h-screen overflow-hidden bg-[#081b30] flex items-center justify-center p-4 sm:p-6 lg:p-10">
      <div className="auth-hero-bg absolute inset-0 -z-20" aria-hidden="true" />
      <div
        className="absolute inset-0 -z-10 bg-gradient-to-br from-[#07192d]/88 via-[#0d2d4e]/80 to-[#061322]/92"
        aria-hidden="true"
      />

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

      <div className="relative z-10 w-full max-w-6xl grid items-center gap-8 lg:grid-cols-[minmax(0,1.05fr)_minmax(380px,480px)] lg:gap-12">
        <section className="auth-hero-copy hidden lg:flex flex-col justify-between text-white pr-4">
          <div>
            <div className="brand-logo-surface inline-flex items-center rounded-xl bg-white/95 px-4 py-2.5 shadow-sm ring-1 ring-white/30">
              <BrandLogo variant="auth" />
            </div>
            <p className="mt-8 text-4xl font-semibold tracking-[-0.03em] leading-[1.08] text-balance text-white">
              {asideHeading}
            </p>
            <p className="mt-4 max-w-[48ch] text-sm leading-6 text-[#d5e7f8]">
              {asideBody}
            </p>
          </div>

          <div className="mt-10 pt-6 border-t border-white/15 space-y-3 text-xs text-[#cfe4f7]">
            <p className="flex items-center gap-2.5">
              <Building2 className="h-4 w-4 shrink-0 text-[#d8ba68]" aria-hidden="true" />
              <span>Goldtech International Distributors, Inc. · Headquarters Operations</span>
            </p>
            <p className="flex items-center gap-2.5">
              <ShieldCheck className="h-4 w-4 shrink-0 text-[#d8ba68]" aria-hidden="true" />
              <span>Authorized staff only · NIST SP 800-63B-4 15-character passphrases</span>
            </p>
          </div>
        </section>

        <main className="auth-card-enter mx-auto w-full max-w-md rounded-2xl bg-surface-pure/96 backdrop-blur-md p-6 sm:p-8 shadow-[0_24px_60px_rgba(4,16,30,0.45)] border border-border-default/60">
          <div className="flex flex-col items-center text-center mb-6">
            <div className="lg:hidden brand-logo-surface inline-flex items-center rounded-xl bg-white/95 px-4 py-2.5 shadow-sm ring-1 ring-white/30">
              <BrandLogo variant="auth" />
            </div>
            <h1 className="text-lg sm:text-xl font-bold text-text-primary leading-tight mt-3 lg:mt-0">
              {title}
            </h1>
            <p className="text-xs text-text-secondary mt-1">{subtitle}</p>
          </div>

          {children}
        </main>
      </div>
    </div>
  );
};
