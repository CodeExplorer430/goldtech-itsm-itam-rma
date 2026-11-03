import { useState } from "react";
import { LogOut, Menu, ShieldCheck, X } from "lucide-react";
import { NavLink, Outlet, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { BrandLogo } from "../components/BrandLogo";
import { Badge } from "../components/ui/Badge";
import { Button } from "../components/ui/Button";
import { ThemeToggle } from "../components/ThemeToggle";
import { cn } from "../lib/cn";
import { personas } from "./personas";

export function AppShell() {
  const { user, logout } = useAuth();
  const navigate = useNavigate();
  const [menuOpen, setMenuOpen] = useState(false);
  const persona = personas.find((item) => item.id === user?.personaId) ?? personas[0];

  function signOut() {
    logout();
    setMenuOpen(false);
    navigate("/login", { replace: true });
  }

  const navigation = (
    <>
      <div className="border-b border-line px-5 py-5">
        <NavLink to="/workspace" className="block rounded-lg" aria-label="Goldtech portal workspace">
          <BrandLogo variant="sidebar" />
        </NavLink>
        <p className="mt-2 text-xs font-semibold tracking-[0.14em] text-brand uppercase">Goldtech service portal</p>
      </div>

      <div className="border-b border-line px-5 py-5">
        <p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Signed in for review</p>
        <p className="mt-2 text-sm font-semibold text-ink">{user?.displayName}</p>
        <p className="mt-1 text-xs leading-5 text-ink-muted">{user?.roleLabel}</p>
      </div>

      <nav className="flex-1 px-3" aria-label={`${persona.shortLabel} navigation`}>
        <p className="px-3 pb-2 text-xs font-semibold tracking-wide text-ink-muted uppercase">{persona.shortLabel} workspace</p>
        <ul className="space-y-1">
          {persona.navigation.map((item) => {
            const Icon = item.icon;
            return (
              <li key={item.to}>
                <NavLink
                  to={item.to}
                  end={item.end}
                  onClick={() => setMenuOpen(false)}
                  className={({ isActive }) => cn(
                    "flex min-h-11 items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium transition-colors",
                    isActive ? "bg-brand-strong text-on-brand shadow-sm" : "text-ink-muted hover:bg-surface-secondary hover:text-ink",
                  )}
                >
                  <Icon className="size-5 shrink-0" aria-hidden="true" />
                  <span>{item.label}</span>
                </NavLink>
              </li>
            );
          })}
        </ul>
      </nav>

      <div className="m-4 rounded-xl bg-gold-soft p-4">
        <div className="flex items-center gap-2 text-sm font-semibold text-gold-ink">
          <ShieldCheck className="size-4" aria-hidden="true" />
          Prototype boundary
        </div>
        <p className="mt-2 text-xs leading-5 text-gold-ink">This prototype login controls presentation only. The API must enforce identity and permissions.</p>
        <Button className="mt-3 w-full" variant="secondary" onClick={signOut}>
          <LogOut className="size-4" aria-hidden="true" />
          Sign out
        </Button>
      </div>
    </>
  );

  return (
    <div className="min-h-screen bg-canvas text-ink lg:grid lg:grid-cols-[280px_minmax(0,1fr)]">
      <aside className="hidden min-h-screen flex-col border-r border-line bg-surface lg:sticky lg:top-0 lg:flex lg:h-screen">{navigation}</aside>

      {menuOpen ? (
        <div className="fixed inset-0 z-50 lg:hidden">
          <button className="absolute inset-0 bg-ink/45" aria-label="Close navigation" onClick={() => setMenuOpen(false)} />
          <aside className="relative z-10 flex h-full w-[min(88vw,320px)] flex-col bg-surface shadow-2xl">
            <button className="absolute top-4 right-4 rounded-lg p-2 text-ink-muted hover:bg-surface-secondary" onClick={() => setMenuOpen(false)} aria-label="Close navigation panel">
              <X className="size-5" aria-hidden="true" />
            </button>
            {navigation}
          </aside>
        </div>
      ) : null}

      <div className="min-w-0">
        <header className="sticky top-0 z-30 flex min-h-16 items-center gap-3 border-b border-line bg-surface/95 px-4 backdrop-blur sm:px-6 lg:px-8">
          <button className="rounded-lg border border-line p-2 text-ink-muted hover:bg-surface-secondary lg:hidden" onClick={() => setMenuOpen(true)} aria-label="Open navigation">
            <Menu className="size-5" aria-hidden="true" />
          </button>
          <div className="min-w-0 flex-1">
            <p className="truncate text-sm font-semibold text-ink">{user?.displayName}</p>
          <p className="truncate text-xs text-ink-muted">{persona.description}</p>
          </div>
          <Badge tone="gold" className="hidden sm:inline-flex">Synthetic data</Badge>
          <ThemeToggle />
          <div className="flex size-9 items-center justify-center rounded-full bg-brand-strong text-sm font-bold text-on-brand" aria-label={`${user?.displayName} profile`}>
            {user?.displayName.split(" ").map((part) => part[0]).join("").slice(0, 2).toUpperCase()}
          </div>
        </header>

        <main className="mx-auto w-full max-w-[1500px] px-4 py-6 sm:px-6 lg:px-8 lg:py-8">
          <Outlet />
        </main>
      </div>
    </div>
  );
}
