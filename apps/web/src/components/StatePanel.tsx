import { AlertTriangle, Ban, Inbox, LoaderCircle, type LucideIcon } from "lucide-react";
import { cn } from "../lib/cn";
import { Button } from "./ui/Button";

type StateKind = "empty" | "loading" | "error" | "unauthorized";

const stateConfig: Record<StateKind, { icon: LucideIcon; iconClass: string }> = {
  empty: { icon: Inbox, iconClass: "bg-surface-secondary text-brand" },
  loading: { icon: LoaderCircle, iconClass: "bg-surface-secondary text-brand" },
  error: { icon: AlertTriangle, iconClass: "bg-danger/10 text-danger" },
  unauthorized: { icon: Ban, iconClass: "bg-warning/10 text-warning" },
};

type StatePanelProps = {
  kind: StateKind;
  title: string;
  description: string;
  actionLabel?: string;
  onAction?: () => void;
  className?: string;
};

export function StatePanel({ kind, title, description, actionLabel, onAction, className }: StatePanelProps) {
  const config = stateConfig[kind];
  const Icon = config.icon;

  return (
    <section className={cn("rounded-xl border border-line bg-surface px-6 py-10 text-center shadow-sm", className)} aria-live={kind === "loading" ? "polite" : undefined}>
      <span className={cn("mx-auto flex size-12 items-center justify-center rounded-xl", config.iconClass)}>
        <Icon className={cn("size-6", kind === "loading" && "animate-spin")} aria-hidden="true" />
      </span>
      <h2 className="mt-4 text-lg font-semibold text-ink">{title}</h2>
      <p className="mx-auto mt-2 max-w-lg text-sm leading-6 text-ink-muted">{description}</p>
      {actionLabel && onAction ? <Button className="mt-5" onClick={onAction}>{actionLabel}</Button> : null}
    </section>
  );
}
