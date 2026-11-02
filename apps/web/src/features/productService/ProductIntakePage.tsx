import { Box, CalendarDays, PackagePlus, Save, ShieldAlert } from "lucide-react";
import { type FormEvent, useState } from "react";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { Field, Input, Select, Textarea } from "../../components/ui/FormField";

type IntakeValues = { source: string; model: string; serial: string; fault: string; received: string; staff: string; warranty: string };
type IntakeErrors = Partial<Record<keyof IntakeValues, string>>;

export function ProductIntakePage() {
  const [values, setValues] = useState<IntakeValues>({ source: "Sample Retailer", model: "Wireless keyboard", serial: "DEMO-SERIAL-001", fault: "A key sometimes repeats during normal use.", received: "2026-03-26", staff: "Taylor Reyes", warranty: "" });
  const [errors, setErrors] = useState<IntakeErrors>({});
  const [saved, setSaved] = useState(false);
  const update = (key: keyof IntakeValues, value: string) => { setValues((current) => ({ ...current, [key]: value })); setSaved(false); };

  function submit(event: FormEvent) {
    event.preventDefault();
    const next: IntakeErrors = {};
    if (!values.source.trim()) next.source = "Enter the customer or retailer reference.";
    if (!values.model.trim()) next.model = "Enter the product model or description.";
    if (!values.serial.trim()) next.serial = "Enter the product serial or external reference.";
    if (values.fault.trim().length < 15) next.fault = "Record the customer-reported symptoms in at least 15 characters.";
    if (!values.received) next.received = "Choose the received date.";
    if (!values.staff.trim()) next.staff = "Enter the fictional receiving staff name.";
    setErrors(next);
    if (!Object.keys(next).length) setSaved(true);
  }

  return (
    <div className="space-y-7">
      <PageHeader title="Product service and RMA intake" description="Record an externally owned customer or retailer product received for service." meta={<Badge tone="gold"><PackagePlus className="mr-1 size-3.5" aria-hidden="true" />External product workflow</Badge>} />

      <aside className="flex items-start gap-3 rounded-2xl bg-gold-soft p-5 text-gold-ink"><ShieldAlert className="mt-0.5 size-5 shrink-0" aria-hidden="true" /><p className="text-sm leading-6"><strong>Ownership boundary:</strong> this product belongs to an external customer or retailer. Do not issue an internal asset tag or mix it with Goldtech-owned equipment.</p></aside>
      {saved ? <p className="rounded-xl bg-success/10 px-4 py-3 text-sm font-medium text-success" role="status">Prototype intake validated. No service case was created or persisted.</p> : null}

      <form onSubmit={submit} noValidate>
        <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
          <div className="space-y-6">
            <Section title="External source" description="Use a fictional customer or retailer reference for prototype review.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field className="sm:col-span-2" label="Customer or retailer reference" htmlFor="source" error={errors.source}><Input id="source" value={values.source} onChange={(event) => update("source", event.target.value)} /></Field>
              </div>
            </Section>

            <Section title="Product identification" description="These fields identify the external product; they never create an internal asset record.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field label="Product model or description" htmlFor="product-model" error={errors.model}><Input id="product-model" value={values.model} onChange={(event) => update("model", event.target.value)} /></Field>
                <Field label="Serial or external reference" htmlFor="product-serial" error={errors.serial}><Input id="product-serial" value={values.serial} onChange={(event) => update("serial", event.target.value)} /></Field>
                <Field className="sm:col-span-2" label="Customer-reported fault" htmlFor="reported-fault" error={errors.fault} hint="Record only what was reported or observed at intake. Do not diagnose the cause."><Textarea id="reported-fault" value={values.fault} onChange={(event) => update("fault", event.target.value)} /></Field>
                <Field className="sm:col-span-2" label="Warranty-related information" htmlFor="warranty" optional hint="Reference information only; the web intake does not approve warranty coverage or settlement."><Input id="warranty" value={values.warranty} onChange={(event) => update("warranty", event.target.value)} placeholder="Optional customer-provided reference" /></Field>
              </div>
            </Section>

            <Section title="Receiving record" description="Capture when and by whom the physical product was received.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field label="Received date" htmlFor="received-date" error={errors.received}><Input id="received-date" type="date" value={values.received} onChange={(event) => update("received", event.target.value)} /></Field>
                <Field label="Receiving staff" htmlFor="receiving-staff" error={errors.staff}><Input id="receiving-staff" value={values.staff} onChange={(event) => update("staff", event.target.value)} /></Field>
              </div>
            </Section>

            <div className="flex flex-col-reverse gap-3 rounded-2xl bg-surface p-4 shadow-[0_10px_32px_rgba(35,52,73,0.07)] sm:flex-row sm:items-center sm:justify-between"><Button variant="ghost">Clear draft</Button><Button type="submit"><Save className="size-4" aria-hidden="true" />Validate prototype intake</Button></div>
          </div>

          <aside className="space-y-6 xl:sticky xl:top-24 xl:self-start">
            <div className="rounded-2xl bg-brand-strong p-5 text-on-brand shadow-[0_12px_30px_rgba(19,84,143,0.2)]"><Box className="size-6" aria-hidden="true" /><h2 className="mt-4 text-lg font-semibold">What happens next</h2><ol className="mt-4 space-y-4 text-sm leading-6 text-on-brand-muted"><li><strong className="text-on-brand">Intake:</strong> this web portal records the external product.</li><li><strong className="text-on-brand">Assessment:</strong> technicians work in WPF.</li><li><strong className="text-on-brand">Return:</strong> this portal records a permitted physical return.</li></ol></div>
            <div className="flex items-start gap-3 rounded-2xl bg-surface p-5 text-sm text-ink-muted shadow-[0_10px_32px_rgba(35,52,73,0.07)]"><CalendarDays className="mt-0.5 size-5 shrink-0 text-brand" aria-hidden="true" /><p className="leading-6">No turnaround time or service-level promise is shown until an approved backend policy supplies one.</p></div>
          </aside>
        </div>
      </form>
    </div>
  );
}
