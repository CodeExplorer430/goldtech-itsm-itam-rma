import { ArrowRight, Plus, Search, ShieldCheck } from "lucide-react";
import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { StatePanel } from "../../components/StatePanel";
import { Badge } from "../../components/ui/Badge";
import { controlClass } from "../../components/ui/FormField";
import { cn } from "../../lib/cn";
import { internalAssets } from "../prototypeData";

const conditionTone = {
  Operational: "success",
  "Diagnostic hold": "warning",
  Maintenance: "brand",
} as const;

export function AssetRegistryPage() {
  const [query, setQuery] = useState("");
  const [department, setDepartment] = useState("All departments");
  const [condition, setCondition] = useState("All conditions");
  const assets = useMemo(() => internalAssets.filter((asset) => {
    const haystack = `${asset.id} ${asset.manufacturer} ${asset.model} ${asset.custodian} ${asset.location}`.toLowerCase();
    return (!query.trim() || haystack.includes(query.trim().toLowerCase())) && (department === "All departments" || asset.department === department) && (condition === "All conditions" || asset.condition === condition);
  }), [condition, department, query]);

  return (
    <div className="space-y-7">
      <PageHeader
        title="Internal Asset Registry"
        description="Search and maintain Goldtech-owned equipment. Customer and retailer products are never included here."
        meta={<Badge tone="gold"><ShieldCheck className="mr-1 size-3.5" aria-hidden="true" />IT-restricted workspace</Badge>}
        actions={<Link className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg bg-brand-strong px-4 py-2 text-sm font-semibold text-on-brand shadow-[0_6px_16px_rgba(19,84,143,0.2)] hover:bg-brand-hover" to="/assets/new"><Plus className="size-4" aria-hidden="true" />Register asset</Link>}
      />

      <Section title="Company asset directory" description="Prototype results use a small synthetic dataset; the API must enforce record access.">
        <div className="grid gap-3 border-b border-line p-4 md:grid-cols-[minmax(260px,1fr)_220px_200px] sm:p-5">
          <div className="relative">
            <Search className="pointer-events-none absolute top-1/2 left-3.5 size-4 -translate-y-1/2 text-ink-muted" aria-hidden="true" />
            <label className="sr-only" htmlFor="asset-search">Search internal assets</label>
            <input id="asset-search" className={cn(controlClass, "pl-10")} value={query} onChange={(event) => setQuery(event.target.value)} placeholder="Asset tag, model, custodian, location" />
          </div>
          <label className="sr-only" htmlFor="department-filter">Department</label>
          <select id="department-filter" className={controlClass} value={department} onChange={(event) => setDepartment(event.target.value)}>
            <option>All departments</option><option>Enterprise Logistics</option><option>Field Operations</option>
          </select>
          <label className="sr-only" htmlFor="condition-filter">Condition</label>
          <select id="condition-filter" className={controlClass} value={condition} onChange={(event) => setCondition(event.target.value)}>
            <option>All conditions</option><option>Operational</option><option>Diagnostic hold</option><option>Maintenance</option>
          </select>
        </div>

        {assets.length ? (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[980px] border-collapse text-left text-sm">
              <thead className="bg-surface-secondary text-xs tracking-wide text-ink-muted uppercase">
                <tr><th className="px-6 py-3 font-semibold">Asset and hardware</th><th className="px-5 py-3 font-semibold">Equipment type</th><th className="px-5 py-3 font-semibold">Custodian</th><th className="px-5 py-3 font-semibold">Location</th><th className="px-5 py-3 font-semibold">Condition</th><th className="px-5 py-3 text-right font-semibold">Action</th></tr>
              </thead>
              <tbody className="divide-y divide-line">
                {assets.map((asset) => (
                  <tr key={asset.id} className="transition hover:bg-canvas">
                    <td className="px-6 py-5"><p className="font-mono font-semibold text-brand">{asset.id}</p><p className="mt-1 font-semibold text-ink">{asset.manufacturer} {asset.model}</p></td>
                    <td className="px-5 py-5 text-ink-muted">{asset.equipmentType}</td>
                    <td className="px-5 py-5"><p className="font-medium text-ink">{asset.custodian}</p><p className="mt-1 text-xs text-ink-muted">{asset.department}</p></td>
                    <td className="px-5 py-5 text-ink-muted">{asset.location}</td>
                    <td className="px-5 py-5"><Badge tone={conditionTone[asset.condition]}>{asset.condition}</Badge>{asset.serviceReference !== "—" ? <p className="mt-2 font-mono text-xs text-ink-muted">{asset.serviceReference}</p> : null}</td>
                    <td className="px-5 py-5 text-right"><Link className="inline-flex min-h-10 items-center gap-2 rounded-lg px-3 font-semibold text-brand hover:bg-surface-secondary" to={`/assets/${asset.id}`}>Inspect <ArrowRight className="size-4" aria-hidden="true" /></Link></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : <StatePanel className="rounded-none border-0 shadow-none" kind="empty" title="No assets match these filters" description="Change the search, department, or condition. No records were modified." actionLabel="Clear filters" onAction={() => { setQuery(""); setDepartment("All departments"); setCondition("All conditions"); }} />}
      </Section>
    </div>
  );
}
