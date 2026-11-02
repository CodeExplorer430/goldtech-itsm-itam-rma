import { ArrowLeft, Boxes, History, MapPin, Printer, QrCode, UserRound } from "lucide-react";
import { Link, useParams } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { StatePanel } from "../../components/StatePanel";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { assetHistory, internalAssets } from "../prototypeData";

export function AssetDetailsPage() {
  const { assetId } = useParams();
  const asset = internalAssets.find((item) => item.id === assetId);
  if (!asset) return <StatePanel kind="error" title="Asset not found" description="This synthetic internal asset does not exist or is not available to the signed-in prototype account." />;

  return (
    <div className="space-y-7">
      <PageHeader
        title={`${asset.id} · ${asset.manufacturer} ${asset.model}`}
        description="Goldtech-owned internal asset. Customer and retailer product information does not belong in this record."
        meta={<><Link className="inline-flex items-center gap-2 text-sm font-semibold text-brand hover:text-brand-hover" to="/assets"><ArrowLeft className="size-4" aria-hidden="true" />Asset Registry</Link><Badge tone="gold">Company-owned</Badge><Badge tone="warning">{asset.condition}</Badge></>}
        actions={<Button variant="secondary"><Printer className="size-4" aria-hidden="true" />Print label preview</Button>}
      />

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_360px]">
        <div className="space-y-6">
          <Section title="Hardware record" description="Authoritative changes will require server validation and resource-scoped authorization.">
            <dl className="grid gap-px bg-line sm:grid-cols-2">
              {[
                ["Manufacturer", asset.manufacturer], ["Model", asset.model], ["Equipment type", asset.equipmentType], ["Service tag", `${asset.id} · immutable`],
              ].map(([label, value]) => <div className="bg-surface p-5" key={label}><dt className="text-xs font-semibold tracking-wide text-ink-muted uppercase">{label}</dt><dd className="mt-2 text-sm font-semibold text-ink">{value}</dd></div>)}
            </dl>
          </Section>

          <Section title="Component inventory" description="Only inventory references are shown; technician repair actions remain in WPF.">
            <ul className="divide-y divide-line">
              {assetHistory.components.map((component) => <li className="flex flex-col gap-2 px-5 py-4 sm:flex-row sm:items-center sm:justify-between sm:px-6" key={component.reference}><div><p className="font-semibold text-ink">{component.name}</p><p className="mt-1 font-mono text-xs text-ink-muted">{component.reference}</p></div><Badge tone="success">{component.state}</Badge></li>)}
            </ul>
          </Section>

          <div className="grid gap-6 lg:grid-cols-2">
            <Section title="Custody history">
              <HistoryList items={assetHistory.custody} icon={UserRound} />
            </Section>
            <Section title="Maintenance history">
              <HistoryList items={assetHistory.maintenance} icon={History} />
            </Section>
          </div>
        </div>

        <aside className="space-y-6">
          <Section title="Opaque QR label preview" description="The preview represents a server-issued reference, not encoded client-side asset data.">
            <div className="p-5">
              <div className="print-surface border border-line p-5 shadow-[0_8px_24px_rgba(35,52,73,0.08)]">
                <div className="flex items-start justify-between gap-4"><div><p className="text-xs font-bold tracking-wide text-brand uppercase">Goldtech IT asset</p><p className="mt-4 font-mono text-lg font-bold text-ink">{asset.id}</p><p className="mt-1 text-sm text-ink-muted">{asset.model}</p></div><QrCode className="size-20 text-ink" strokeWidth={1.5} aria-label="Opaque QR reference preview" /></div>
                <p className="mt-5 border-t border-line pt-3 text-center text-[10px] font-semibold tracking-[0.14em] text-ink-muted uppercase">Property of Goldtech · Do not remove</p>
              </div>
            </div>
          </Section>

          <Section title="Current custody">
            <div className="space-y-4 p-5 text-sm">
              <p className="flex items-start gap-3"><UserRound className="mt-0.5 size-5 shrink-0 text-brand" aria-hidden="true" /><span><strong className="block text-ink">{asset.custodian}</strong><span className="text-ink-muted">{asset.department}</span></span></p>
              <p className="flex items-start gap-3"><MapPin className="mt-0.5 size-5 shrink-0 text-brand" aria-hidden="true" /><span className="text-ink-muted">{asset.location}</span></p>
            </div>
          </Section>

          <aside className="rounded-2xl bg-gold-soft p-5 text-gold-ink"><div className="flex items-center gap-2 font-semibold"><Boxes className="size-5" aria-hidden="true" />Internal asset boundary</div><p className="mt-2 text-sm leading-6">Custody updates are web-owned, but the backend must validate every transition. No client-side role check provides authorization.</p></aside>
        </aside>
      </div>
    </div>
  );
}

function HistoryList({ items, icon: Icon }: { items: Array<{ title: string; detail: string; at: string }>; icon: typeof History }) {
  return <ol className="divide-y divide-line">{items.map((item) => <li className="flex gap-3 px-5 py-4" key={`${item.title}-${item.at}`}><span className="flex size-8 shrink-0 items-center justify-center rounded-lg bg-surface-secondary text-brand"><Icon className="size-4" aria-hidden="true" /></span><div><p className="text-sm font-semibold text-ink">{item.title}</p><p className="mt-1 text-xs leading-5 text-ink-muted">{item.detail}</p><time className="mt-2 block text-xs text-ink-muted">{item.at}</time></div></li>)}</ol>;
}
