import { ArrowLeft, ClipboardCheck, FileText, LockKeyhole, Printer, Save, ShieldCheck } from "lucide-react";
import { type FormEvent, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { StatePanel } from "../../components/StatePanel";
import { Timeline } from "../../components/Timeline";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { Field, Input } from "../../components/ui/FormField";
import { sampleRma } from "../prototypeData";

export function ProductReturnPage() {
  const { caseId } = useParams();
  const [approvalReference, setApprovalReference] = useState("");
  const [receivingParty, setReceivingParty] = useState("");
  const [returnTime, setReturnTime] = useState("");
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [saved, setSaved] = useState(false);
  if (caseId !== sampleRma.id) return <StatePanel kind="error" title="Service case not found" description="This synthetic external-product case does not exist or is not available to the signed-in prototype account." />;

  function submit(event: FormEvent) {
    event.preventDefault();
    const next: Record<string, string> = {};
    if (!approvalReference.trim()) next.approval = "Record the external approval or paper authorization reference.";
    if (!receivingParty.trim()) next.party = "Enter the person or organization receiving the product.";
    if (!returnTime) next.time = "Enter the physical return date and time.";
    setErrors(next);
    if (!Object.keys(next).length) setSaved(true);
  }

  return (
    <div className="space-y-7">
      <PageHeader title={`${sampleRma.id} · ${sampleRma.product}`} description="Record a permitted physical return for this externally owned product." meta={<><Link className="inline-flex items-center gap-2 text-sm font-semibold text-brand hover:text-brand-hover" to="/product-service/new"><ArrowLeft className="size-4" aria-hidden="true" />Product intake</Link><Badge tone="gold">External product</Badge><Badge tone="success">{sampleRma.state}</Badge></>} actions={<Button variant="secondary"><Printer className="size-4" aria-hidden="true" />Print return form</Button>} />

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_360px]">
        <div className="space-y-6">
          <Section title="Case progress" description="The proposed workflow remains subject to the approved backend state model.">
            <div className="p-5 sm:p-6"><Timeline items={sampleRma.timeline} /></div>
          </Section>

          <Section title="Technical assessment" description="Synchronized from the technician workbench and read-only in the web portal." action={<Badge><LockKeyhole className="mr-1 size-3" aria-hidden="true" />Read-only</Badge>}>
            <div className="space-y-4 p-5 sm:p-6">
              <div className="rounded-xl bg-surface-secondary p-4"><p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Requester-relevant assessment</p><p className="mt-2 text-sm leading-6 text-ink">{sampleRma.technicalAssessment}</p></div>
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl bg-success/10 p-4"><div><p className="text-xs font-semibold tracking-wide text-success uppercase">Technical disposition</p><p className="mt-1 font-semibold text-ink">{sampleRma.disposition}</p></div><ShieldCheck className="size-6 text-success" aria-hidden="true" /></div>
            </div>
          </Section>

          <form onSubmit={submit} noValidate>
            <Section title="Record the physical return" description="This records an existing authorization; it does not approve the release.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field label="External approval reference" htmlFor="approval-reference" error={errors.approval} hint="Reference the approved paper or external authorization."><Input id="approval-reference" value={approvalReference} onChange={(event) => { setApprovalReference(event.target.value); setSaved(false); }} /></Field>
                <Field label="Receiving party" htmlFor="receiving-party" error={errors.party}><Input id="receiving-party" value={receivingParty} onChange={(event) => { setReceivingParty(event.target.value); setSaved(false); }} placeholder="Person or organization receiving the item" /></Field>
                <Field className="sm:col-span-2" label="Physical return date and time" htmlFor="return-time" error={errors.time}><Input id="return-time" type="datetime-local" value={returnTime} onChange={(event) => { setReturnTime(event.target.value); setSaved(false); }} /></Field>
              </div>
              <div className="flex flex-col gap-3 border-t border-line px-5 py-4 sm:flex-row sm:items-center sm:justify-between sm:px-6">
                <p className="text-xs leading-5 text-ink-muted">Prototype validation only; no operational status changes are made.</p>
                <Button type="submit"><Save className="size-4" aria-hidden="true" />Record prototype return</Button>
              </div>
            </Section>
          </form>
          {saved ? <p className="rounded-xl bg-success/10 px-4 py-3 text-sm font-medium text-success" role="status">Prototype return validated. No release was authorized and no server record was changed.</p> : null}
        </div>

        <aside className="space-y-6">
          <Section title="External product summary">
            <dl className="divide-y divide-line px-5 text-sm">
              <Row label="Case" value={sampleRma.id} mono /><Row label="Source" value={sampleRma.source} /><Row label="Product" value={sampleRma.product} /><Row label="Serial" value={sampleRma.serial} mono /><Row label="Received" value={sampleRma.receivedDate} />
            </dl>
          </Section>

          <Section title="Printable signature area" description="The physical receiving signature is captured on paper, outside this application.">
            <div className="p-5">
              <div className="print-surface border border-line p-5 shadow-[0_8px_24px_rgba(35,52,73,0.08)]">
                <div className="flex items-center gap-2 text-brand"><FileText className="size-5" aria-hidden="true" /><span className="text-xs font-bold tracking-wide uppercase">Return record</span></div>
                <p className="mt-4 font-mono text-sm font-bold text-ink">{sampleRma.id}</p>
                <div className="mt-12 border-b border-ink/40" aria-hidden="true" />
                <p className="mt-2 text-xs text-ink-muted">Physical receiving signature</p>
                <div className="mt-8 border-b border-ink/40" aria-hidden="true" />
                <p className="mt-2 text-xs text-ink-muted">Printed name and date</p>
              </div>
            </div>
          </Section>

          <aside className="rounded-2xl bg-gold-soft p-5 text-gold-ink"><div className="flex items-center gap-2 font-semibold"><ClipboardCheck className="size-5" aria-hidden="true" />Return boundary</div><p className="mt-2 text-sm leading-6">The web portal records the handover after the external approval reference is available. It does not replace physical signatures or authorize the return.</p></aside>
        </aside>
      </div>
    </div>
  );
}

function Row({ label, value, mono = false }: { label: string; value: string; mono?: boolean }) {
  return <div className="flex justify-between gap-4 py-4"><dt className="text-ink-muted">{label}</dt><dd className={mono ? "font-mono font-semibold text-ink" : "text-right font-medium text-ink"}>{value}</dd></div>;
}
