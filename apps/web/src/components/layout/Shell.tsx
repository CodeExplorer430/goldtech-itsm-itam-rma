import React, { useState, useEffect } from "react";
import { Outlet, useLocation } from "react-router-dom";
import { Header } from "./Header";
import { Sidebar } from "./Sidebar";
import { useAuth } from "../../lib/auth-context";
import { LoginForm } from "../auth/LoginForm";

export const Shell: React.FC = () => {
  const { isAuthenticated, isLoading } = useAuth();
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const [slowWarmup, setSlowWarmup] = useState(false);
  const location = useLocation();

  // Close mobile drawer upon navigating
  useEffect(() => {
    setMobileMenuOpen(false);
  }, [location.pathname]);

  useEffect(() => {
    if (!isLoading) {
      setSlowWarmup(false);
      return;
    }
    const timer = window.setTimeout(() => setSlowWarmup(true), 2500);
    return () => window.clearTimeout(timer);
  }, [isLoading]);

  if (isLoading) {
    return (
      <div className="min-h-screen bg-canvas flex items-center justify-center p-4">
        <div className="flex flex-col items-center gap-3 text-center max-w-sm">
          <div className="h-8 w-8 animate-spin rounded-full border-3 border-brand-primary border-t-transparent" />
          <span className="text-xs text-text-secondary font-medium">
            Verifying session...
          </span>
          {slowWarmup && (
            <span className="text-3xs text-text-secondary/80">
              Staging service may be waking up from idle sleep. Please wait a moment.
            </span>
          )}
        </div>
      </div>
    );
  }

  if (!isAuthenticated) {
    return <LoginForm />;
  }

  return (
    <div className="min-h-screen bg-canvas text-text-primary flex flex-col font-sans">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:absolute focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-brand-primary focus:px-4 focus:py-2 focus:text-white focus:outline-none focus:ring-2 focus:ring-focus-ring"
      >
        Skip to main content
      </a>

      <Header
        onToggleMobileMenu={() => setMobileMenuOpen((prev) => !prev)}
        isMobileMenuOpen={mobileMenuOpen}
      />

      <div className="flex flex-1">
        <Sidebar
          isOpen={mobileMenuOpen}
          onClose={() => setMobileMenuOpen(false)}
        />
        <main
          id="main-content"
          tabIndex={-1}
          className="flex-1 p-3 sm:p-5 md:p-6 max-w-7xl mx-auto w-full overflow-x-hidden"
        >
          <div key={location.pathname} className="route-stage-enter">
            <Outlet />
          </div>
        </main>
      </div>
    </div>
  );
};
