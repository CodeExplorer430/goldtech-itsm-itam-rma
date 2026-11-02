import { ArrowRight, Inbox, Laptop, Plus, Search } from "lucide-react";
import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { StatePanel } from "../../components/StatePanel";
import { Badge } from "../../components/ui/Badge";
import { controlClass } from "../../components/ui/FormField";
import { cn } from "../../lib/cn";
import { supportTickets, type TicketStatus } from "../prototypeData";

const statusTone: Record<TicketStatus, "brand" | "warning" | "success"> = {
  Assigned: "brand",
  "Awaiting requester": "warning",
  Resolved: "success",
};

const filters = ["All", "Assigned", "Awaiting requester", "Resolved"] as const;

export function SupportListPage() {
  const [query, setQuery] = useState("");
  const [filter, setFilter] = useState<(typeof filters)[number]>("All");
  const visibleTickets = useMemo(() => {
    const normalized = query.trim().toLowerCase();
    return supportTickets.filter((ticket) => {
      const matchesFilter = filter === "All" || ticket.status === filter;
      const matchesQuery = !normalized || `${ticket.id} ${ticket.title} ${ticket.category}`.toLowerCase().includes(normalized);
      return matchesFilter && matchesQuery;
    });
  }, [filter, query]);

  return (
    <div className="space-y-7">
      <PageHeader
        title="My Support"
        description="Track your requests, review updates, or ask the support team for help."
        actions={<Link className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg bg-brand-strong px-4 py-2 text-sm font-semibold text-on-brand shadow-[0_6px_16px_rgba(19,84,143,0.2)] transition hover:bg-brand-hover" to="/support/new"><Plus className="size-4" aria-hidden="true" />New support request</Link>}
      />

      <Section title="Your requests" description="Only requester-visible information is shown in this prototype.">
        <div className="border-b border-line p-4 sm:p-5">
          <div className="relative max-w-2xl">
            <Search className="pointer-events-none absolute top-1/2 left-3.5 size-4 -translate-y-1/2 text-ink-muted" aria-hidden="true" />
            <label className="sr-only" htmlFor="ticket-search">Search requests</label>
            <input id="ticket-search" className={cn(controlClass, "pl-10")} value={query} onChange={(event) => setQuery(event.target.value)} placeholder="Search by ticket number, subject, or category" />
          </div>
          <div className="mt-4 flex gap-2 overflow-x-auto pb-1" aria-label="Request status filters">
            {filters.map((item) => (
              <button key={item} className={cn("min-h-10 shrink-0 rounded-full border px-4 text-sm font-semibold transition", filter === item ? "border-brand-strong bg-brand-strong text-on-brand" : "border-line bg-surface text-ink-muted hover:border-brand/35 hover:text-ink")} onClick={() => setFilter(item)}>{item}</button>
            ))}
          </div>
        </div>

        {visibleTickets.length ? (
          <ul className="divide-y divide-line">
            {visibleTickets.map((ticket) => (
              <li key={ticket.id}>
                <Link to={`/support/${ticket.id}`} className="group grid gap-4 px-5 py-5 transition hover:bg-canvas sm:grid-cols-[minmax(0,1fr)_auto] sm:items-center sm:px-6">
                  <div className="min-w-0">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="font-mono text-sm font-semibold text-brand">{ticket.id}</span>
                      <Badge tone={statusTone[ticket.status]}>{ticket.status}</Badge>
                    </div>
                    <h2 className="mt-2 text-base font-semibold text-ink group-hover:text-brand">{ticket.title}</h2>
                    <p className="mt-1 text-sm text-ink-muted">{ticket.category} · Submitted {ticket.submittedAt}</p>
                    {ticket.affectedAsset ? <p className="mt-2 flex items-center gap-2 text-sm text-ink-muted"><Laptop className="size-4" aria-hidden="true" />{ticket.affectedAsset}</p> : null}
                  </div>
                  <span className="inline-flex items-center gap-2 text-sm font-semibold text-brand">View request <ArrowRight className="size-4 transition-transform group-hover:translate-x-1" aria-hidden="true" /></span>
                </Link>
              </li>
            ))}
          </ul>
        ) : (
          <StatePanel className="rounded-none border-0 shadow-none" kind="empty" title="No matching requests" description="Try a different status or search term. Your request history has not been changed." actionLabel="Clear filters" onAction={() => { setQuery(""); setFilter("All"); }} />
        )}
      </Section>

      <aside className="flex items-start gap-3 rounded-2xl bg-brand-strong px-5 py-4 text-on-brand shadow-[0_10px_30px_rgba(19,84,143,0.18)]">
        <Inbox className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
        <p className="text-sm leading-6"><strong>Need to add information?</strong> Open the request and send a requester-visible update. Technical work remains in the technician workbench.</p>
      </aside>
    </div>
  );
}
