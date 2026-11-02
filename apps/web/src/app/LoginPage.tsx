import { useState, type FormEvent } from "react";
import {
  AlertCircle,
  ArrowRight,
  Boxes,
  Eye,
  EyeOff,
  KeyRound,
  LifeBuoy,
  LockKeyhole,
  PackageCheck,
  UserRound,
} from "lucide-react";
import { Navigate, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { BrandLogo } from "../components/BrandLogo";
import { Button } from "../components/ui/Button";
import { ThemeToggle } from "../components/ThemeToggle";
import { personas } from "./personas";

const capabilities = [
  { icon: LifeBuoy, title: "Employee support", detail: "Submit requests and follow permitted updates." },
  { icon: Boxes, title: "Internal assets", detail: "Administer Goldtech-owned equipment and custody." },
  { icon: PackageCheck, title: "Product service", detail: "Record external product intake and returns." },
];

export function LoginPage() {
  const { user, login } = useAuth();
  const navigate = useNavigate();
  const [username, setUsername] = useState("");
  const [accessKey, setAccessKey] = useState("");
  const [showAccessKey, setShowAccessKey] = useState(false);
  const [error, setError] = useState("");

  if (user) {
    const defaultPath = personas.find((item) => item.id === user.personaId)?.defaultPath ?? "/";
    return <Navigate replace to={defaultPath} />;
  }

  function clearError() {
    if (error) setError("");
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");

    if (!username.trim() || !accessKey) {
      setError("Enter both your prototype username and access key.");
      return;
    }

    const sessionUser = login(username, accessKey);
    if (!sessionUser) {
      setError("We couldn't sign you in. Check the username and access key, then try again.");
      return;
    }

    const defaultPath = personas.find((item) => item.id === sessionUser.personaId)?.defaultPath ?? "/";
    navigate(defaultPath, { replace: true });
  }

  return (
    <main className="min-h-screen bg-surface lg:grid lg:grid-cols-[minmax(0,1.08fr)_minmax(460px,0.92fr)]">
      <section className="relative hidden min-h-screen overflow-hidden bg-brand-strong px-12 py-8 text-on-brand lg:flex lg:flex-col xl:px-16 xl:py-10" aria-label="Goldtech portal overview">
        <div className="pointer-events-none absolute -top-36 -right-28 size-[430px] rounded-full border border-on-brand/10" aria-hidden="true" />
        <div className="pointer-events-none absolute -top-18 -right-54 size-[430px] rounded-full border border-gold/35" aria-hidden="true" />

        <div className="relative my-auto max-w-3xl py-10 xl:py-12">
          <div className="mb-6 h-1 w-12 rounded-full bg-gold" aria-hidden="true" />
          <h1 className="max-w-[620px] text-[2.75rem] leading-[1.08] font-semibold tracking-[-0.025em] text-balance xl:text-5xl">Service work, organized around the task at hand.</h1>
          <p className="mt-5 max-w-[620px] text-base leading-7 text-on-brand-muted">
            One focused portal for employee requests, authorized internal asset administration, and external product service intake.
          </p>

          <ul className="mt-8 max-w-[620px] divide-y divide-on-brand/10">
            {capabilities.map((capability) => {
              const Icon = capability.icon;
              return (
                <li key={capability.title} className="flex items-start gap-4 py-3.5 first:pt-0 last:pb-0">
                  <span className="flex size-9 shrink-0 items-center justify-center rounded-lg border border-on-brand/10 bg-on-brand/10 text-on-brand">
                    <Icon className="size-[18px]" aria-hidden="true" />
                  </span>
                  <div>
                    <h2 className="text-sm font-semibold text-on-brand">{capability.title}</h2>
                    <p className="mt-1 text-sm leading-6 text-on-brand-muted">{capability.detail}</p>
                  </div>
                </li>
              );
            })}
          </ul>
        </div>

        <p className="relative text-xs leading-5 text-on-brand-muted">Frontend review environment · Synthetic data only</p>
      </section>

      <section className="relative flex min-h-screen flex-col bg-surface">
        <ThemeToggle className="absolute top-5 right-5 z-10" />
        <div className="h-1 w-full bg-gold lg:hidden" aria-hidden="true" />
        <div className="flex flex-1 items-center justify-center px-5 py-10 sm:px-10 lg:px-12 xl:px-16">
          <div className="w-full max-w-[440px]">
            <BrandLogo variant="auth" className="mx-auto mb-9" />

            <div>
              <h1 className="text-3xl font-semibold tracking-[-0.025em] text-ink sm:text-[2.125rem]">Welcome back</h1>
              <p className="mt-3 max-w-md text-sm leading-6 text-ink-muted">
                Sign in with the temporary account provided for frontend review.
              </p>
            </div>

            <form className="mt-8 space-y-5" onSubmit={submit} noValidate>
              <div>
                <label htmlFor="username" className="text-sm font-semibold text-ink">Username</label>
                <div className="relative mt-2">
                  <UserRound className="pointer-events-none absolute top-3.5 left-3.5 size-5 text-ink-muted" aria-hidden="true" />
                  <input
                    id="username"
                    name="username"
                    autoComplete="username"
                    value={username}
                    onChange={(event) => { setUsername(event.target.value); clearError(); }}
                    required
                    className="min-h-12 w-full rounded-lg border border-line bg-canvas/60 py-2.5 pr-4 pl-11 text-sm text-ink shadow-[0_1px_2px_rgba(35,52,73,0.04)] transition-[border-color,background-color,box-shadow] placeholder:text-ink-muted/65 hover:border-brand/45 focus:border-focus focus:bg-surface focus:shadow-[0_0_0_3px_rgba(33,116,200,0.12)]"
                    placeholder="Enter your username"
                    aria-describedby={error ? "login-error" : undefined}
                    aria-invalid={Boolean(error)}
                  />
                </div>
              </div>

              <div>
                <div className="flex items-center justify-between gap-3">
                  <label htmlFor="access-key" className="text-sm font-semibold text-ink">Access key</label>
                  <span className="text-xs text-ink-muted">Case-sensitive</span>
                </div>
                <div className="relative mt-2">
                  <KeyRound className="pointer-events-none absolute top-3.5 left-3.5 size-5 text-ink-muted" aria-hidden="true" />
                  <input
                    id="access-key"
                    name="access-key"
                    type={showAccessKey ? "text" : "password"}
                    autoComplete="current-password"
                    value={accessKey}
                    onChange={(event) => { setAccessKey(event.target.value); clearError(); }}
                    required
                    className="min-h-12 w-full rounded-lg border border-line bg-canvas/60 py-2.5 pr-12 pl-11 text-sm text-ink shadow-[0_1px_2px_rgba(35,52,73,0.04)] transition-[border-color,background-color,box-shadow] placeholder:text-ink-muted/65 hover:border-brand/45 focus:border-focus focus:bg-surface focus:shadow-[0_0_0_3px_rgba(33,116,200,0.12)]"
                    placeholder="Enter your access key"
                    aria-describedby={error ? "login-error" : "session-note"}
                    aria-invalid={Boolean(error)}
                  />
                  <button
                    type="button"
                    onClick={() => setShowAccessKey((visible) => !visible)}
                    className="absolute top-1.5 right-1.5 flex size-9 items-center justify-center rounded-md text-ink-muted transition-colors hover:bg-surface-secondary hover:text-ink"
                    aria-label={showAccessKey ? "Hide access key" : "Show access key"}
                    aria-pressed={showAccessKey}
                  >
                    {showAccessKey ? <EyeOff className="size-5" aria-hidden="true" /> : <Eye className="size-5" aria-hidden="true" />}
                  </button>
                </div>
              </div>

              {error ? (
                <div id="login-error" role="alert" className="flex items-start gap-2.5 rounded-lg bg-danger/10 px-4 py-3 text-sm leading-5 text-danger">
                  <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
                  <span>{error}</span>
                </div>
              ) : null}

              <Button className="min-h-12 w-full" type="submit">
                Sign in
                <ArrowRight className="size-4" aria-hidden="true" />
              </Button>
            </form>

            <div id="session-note" className="mt-6 flex items-start gap-3 text-sm leading-6 text-ink-muted">
              <LockKeyhole className="mt-0.5 size-4 shrink-0 text-brand" aria-hidden="true" />
              <p>This review session stays only in this browser tab and ends when the page refreshes.</p>
            </div>
          </div>
        </div>

        <footer className="px-5 pb-6 text-center text-xs text-ink-muted sm:px-10 lg:px-12 xl:px-16">
          Prototype interface only. Backend identity and authorization are not connected.
        </footer>
      </section>
    </main>
  );
}
