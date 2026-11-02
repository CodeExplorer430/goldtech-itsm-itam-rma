import { Badge } from "../components/ui/Badge";
import { StatePanel } from "../components/StatePanel";

type PlannedScreenProps = {
  eyebrow: string;
  title: string;
  screenId: string;
  description: string;
};

export function PlannedScreen({ eyebrow, title, screenId, description }: PlannedScreenProps) {
  return (
    <div>
      <div className="flex flex-wrap items-center gap-3">
        <Badge tone="brand">{screenId}</Badge>
        <Badge>Foundation route</Badge>
      </div>
      <p className="mt-6 text-sm font-semibold tracking-[0.14em] text-brand uppercase">{eyebrow}</p>
      <h1 className="mt-2 text-3xl font-semibold tracking-tight text-ink">{title}</h1>
      <p className="mt-3 max-w-2xl text-base leading-7 text-ink-muted">{description}</p>
      <StatePanel
        className="mt-8"
        kind="empty"
        title="Screen foundation is ready"
        description="This approved route is connected to the responsive shell. Feature content will be added in the next implementation slice using synthetic data and typed service boundaries."
      />
    </div>
  );
}
