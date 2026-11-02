import type { HTMLAttributes, ReactNode } from "react";
import { cn } from "../lib/cn";

type SectionProps = HTMLAttributes<HTMLElement> & {
  title?: string;
  description?: string;
  action?: ReactNode;
};

export function Section({ title, description, action, className, children, ...props }: SectionProps) {
  return (
    <section className={cn("rounded-2xl bg-surface shadow-[0_10px_32px_rgba(35,52,73,0.07)]", className)} {...props}>
      {title || description || action ? (
        <div className="flex flex-col gap-3 border-b border-line px-5 py-5 sm:flex-row sm:items-start sm:justify-between sm:px-6">
          <div>
            {title ? <h2 className="text-lg font-semibold tracking-[-0.01em] text-ink">{title}</h2> : null}
            {description ? <p className="mt-1 max-w-3xl text-sm leading-6 text-ink-muted">{description}</p> : null}
          </div>
          {action ? <div className="shrink-0">{action}</div> : null}
        </div>
      ) : null}
      {children}
    </section>
  );
}
