import { Check, Circle } from "lucide-react";
import { cn } from "../lib/cn";

type TimelineItem = { title: string; detail: string; at?: string; complete: boolean };

export function Timeline({ items, compact = false }: { items: TimelineItem[]; compact?: boolean }) {
  return (
    <ol className="relative" aria-label="Status timeline">
      {items.map((item, index) => (
        <li key={`${item.title}-${index}`} className={cn("relative grid grid-cols-[32px_minmax(0,1fr)] gap-3", !compact && "pb-7 last:pb-0")}>
          {index < items.length - 1 ? <span className="absolute top-8 bottom-0 left-[15px] w-px bg-line" aria-hidden="true" /> : null}
          <span className={cn("relative z-10 flex size-8 items-center justify-center rounded-full", item.complete ? "bg-success text-canvas" : "border border-brand/25 bg-surface-secondary text-brand")}>
            {item.complete ? <Check className="size-4" aria-hidden="true" /> : <Circle className="size-3 fill-current" aria-hidden="true" />}
          </span>
          <div className={cn(compact ? "pb-5" : "pt-0.5")}>
            <div className="flex flex-wrap items-baseline justify-between gap-2">
              <p className="text-sm font-semibold text-ink">{item.title}</p>
              {item.at ? <time className="text-xs text-ink-muted">{item.at}</time> : null}
            </div>
            <p className="mt-1 text-sm leading-5 text-ink-muted">{item.detail}</p>
          </div>
        </li>
      ))}
    </ol>
  );
}
