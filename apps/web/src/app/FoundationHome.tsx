import { ArrowRight, Boxes, LifeBuoy, PackageCheck } from "lucide-react";
import { Link } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { Badge } from "../components/ui/Badge";

const workspaces = [
  {
    personaId: "employee",
    title: "Employee support",
    description: "Request help, review AI wording suggestions, and follow requester-visible progress.",
    to: "/support",
    icon: LifeBuoy,
    label: "Open My Support",
  },
  {
    personaId: "asset-admin",
    title: "Internal assets",
    description: "Administer Goldtech-owned equipment, service tags, custody, and label previews.",
    to: "/assets",
    icon: Boxes,
    label: "Open Asset Registry",
  },
  {
    personaId: "product-service",
    title: "External product service",
    description: "Record customer or retailer product intake and permitted physical return workflows.",
    to: "/product-service/new",
    icon: PackageCheck,
    label: "Open Product Service",
  },
];

export function FoundationHome() {
  const { user } = useAuth();
  const workspace = workspaces.find((item) => item.personaId === user?.personaId) ?? workspaces[0];
  const Icon = workspace.icon;

  return (
    <div>
      <div className="flex flex-wrap items-center gap-3">
        <Badge tone="brand">SPEC-002 approved</Badge>
        <Badge>Frontend foundation</Badge>
      </div>
      <div className="mt-5 max-w-3xl">
        <p className="text-sm font-semibold tracking-[0.14em] text-brand uppercase">Goldtech ITSM · ITAM · RMA</p>
        <h1 className="mt-2 text-3xl font-semibold tracking-tight text-ink sm:text-4xl">Your role-specific workspace is ready.</h1>
        <p className="mt-4 text-base leading-7 text-ink-muted">
          This frontend foundation establishes the shared brand, responsive navigation, accessible interaction states, and strict role and domain boundaries for the web portal.
        </p>
      </div>

      <section className="mt-8 max-w-2xl" aria-labelledby="workspace-heading">
        <article className="group rounded-xl border border-line bg-surface p-6 shadow-sm transition hover:-translate-y-0.5 hover:border-brand/30 hover:shadow-md">
          <span className="flex size-11 items-center justify-center rounded-xl bg-surface-secondary text-brand">
            <Icon className="size-5" aria-hidden="true" />
          </span>
          <h2 id="workspace-heading" className="mt-5 text-lg font-semibold text-ink">{workspace.title}</h2>
          <p className="mt-2 text-sm leading-6 text-ink-muted">{workspace.description}</p>
          <Link to={workspace.to} className="mt-5 inline-flex min-h-10 items-center gap-2 rounded-lg text-sm font-semibold text-brand hover:text-brand-hover">
            {workspace.label}
            <ArrowRight className="size-4 transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
          </Link>
        </article>
      </section>

      <aside className="mt-6 rounded-xl border border-gold/30 bg-gold-soft px-5 py-4 text-sm leading-6 text-gold-ink">
        <strong>Prototype notice:</strong> synthetic login accounts help review role-specific layouts. They do not provide production authentication, authorize server records, or persist operational data.
      </aside>
    </div>
  );
}
