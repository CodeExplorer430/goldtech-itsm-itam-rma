import { ArrowLeft, Boxes, Save, ShieldCheck } from "lucide-react";
import { type FormEvent, useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { Field, Input, Select } from "../../components/ui/FormField";

type FormErrors = Partial<Record<"type" | "manufacturer" | "model" | "custodian" | "location", string>>;

export function RegisterAssetPage() {
  const [values, setValues] = useState({ type: "", manufacturer: "", model: "", component: "", custodian: "", location: "" });
  const [errors, setErrors] = useState<FormErrors>({});
  const [saved, setSaved] = useState(false);
  const dirty = Object.values(values).some(Boolean) && !saved;

  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => { if (dirty) event.preventDefault(); };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  function update(key: keyof typeof values, value: string) {
    setValues((current) => ({ ...current, [key]: value }));
    setSaved(false);
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    const next: FormErrors = {};
    if (!values.type) next.type = "Choose an equipment type.";
    if (!values.manufacturer.trim()) next.manufacturer = "Enter the manufacturer.";
    if (!values.model.trim()) next.model = "Enter the model name or number.";
    if (!values.custodian) next.custodian = "Choose an initial custodian or staging pool.";
    if (!values.location.trim()) next.location = "Enter the current physical location.";
    setErrors(next);
    if (!Object.keys(next).length) setSaved(true);
  }

  return (
    <div className="space-y-7">
      <PageHeader title="Register an internal asset" description="Create a Goldtech-owned equipment record. The server will assign the authoritative immutable identifier." meta={<><Link className="inline-flex items-center gap-2 text-sm font-semibold text-brand hover:text-brand-hover" to="/assets"><ArrowLeft className="size-4" aria-hidden="true" />Asset Registry</Link><Badge tone="gold"><ShieldCheck className="mr-1 size-3" aria-hidden="true" />IT-restricted</Badge></>} />

      {dirty ? <p className="rounded-xl bg-gold-soft px-4 py-3 text-sm font-medium text-gold-ink" role="status">Unsaved prototype changes are present on this page.</p> : null}
      {saved ? <p className="rounded-xl bg-success/10 px-4 py-3 text-sm font-medium text-success" role="status">Prototype asset validated. Its identifier remains pending because no server record was created.</p> : null}

      <form onSubmit={submit} noValidate>
        <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
          <div className="space-y-6">
            <Section title="Asset identification" description="The immutable asset tag is system-managed and cannot be predicted by this frontend.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <div className="sm:col-span-2 flex items-center justify-between gap-4 rounded-xl bg-surface-secondary p-4"><div><p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">System-managed asset tag</p><p className="mt-1 font-mono text-lg font-bold text-brand">Pending server assignment</p></div><Boxes className="size-8 text-brand" aria-hidden="true" /></div>
                <Field label="Equipment type" htmlFor="equipment-type" error={errors.type}><Select id="equipment-type" value={values.type} onChange={(event) => update("type", event.target.value)}><option value="">Choose a type</option><option>Desktop workstation</option><option>Mobile workstation</option><option>Monitor</option><option>Network equipment</option></Select></Field>
                <Field label="Manufacturer" htmlFor="manufacturer" error={errors.manufacturer}><Input id="manufacturer" value={values.manufacturer} onChange={(event) => update("manufacturer", event.target.value)} placeholder="e.g. Dell" /></Field>
                <Field className="sm:col-span-2" label="Model name or number" htmlFor="model" error={errors.model}><Input id="model" value={values.model} onChange={(event) => update("model", event.target.value)} placeholder="e.g. OptiPlex 7090" /></Field>
              </div>
            </Section>

            <Section title="Optional component inventory" description="Record an installed component reference without adding technician repair actions.">
              <div className="p-5 sm:p-6"><Field label="Component description or inventory reference" htmlFor="component" optional><Input id="component" value={values.component} onChange={(event) => update("component", event.target.value)} placeholder="e.g. SSD-EXAMPLE-014 · 512 GB SSD" /></Field></div>
            </Section>

            <Section title="Custody and location" description="Assign the equipment to a fictional prototype custodian or staging pool.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field label="Initial custodian" htmlFor="custodian" error={errors.custodian}><Select id="custodian" value={values.custodian} onChange={(event) => update("custodian", event.target.value)}><option value="">Choose a custodian</option><option>Alex Santos</option><option>IT staging pool</option></Select></Field>
                <Field label="Current physical location" htmlFor="location" error={errors.location}><Input id="location" value={values.location} onChange={(event) => update("location", event.target.value)} placeholder="Sample Office · Floor 2" /></Field>
              </div>
            </Section>

            <div className="flex flex-col-reverse gap-3 rounded-2xl bg-surface p-4 shadow-[0_10px_32px_rgba(35,52,73,0.07)] sm:flex-row sm:items-center sm:justify-between">
              <Link className="inline-flex min-h-11 items-center justify-center rounded-lg px-4 text-sm font-semibold text-ink-muted hover:bg-surface-secondary" to="/assets">Cancel</Link>
              <Button type="submit"><Save className="size-4" aria-hidden="true" />Validate prototype asset</Button>
            </div>
          </div>

          <aside className="xl:sticky xl:top-24 xl:self-start">
            <div className="rounded-2xl bg-brand-strong p-5 text-on-brand shadow-[0_12px_30px_rgba(19,84,143,0.2)]"><h2 className="text-lg font-semibold">Registration boundary</h2><p className="mt-3 text-sm leading-6 text-on-brand-muted">This page prepares an internal asset record only. It does not register customer products, approve procurement, or generate an authoritative tag or QR payload.</p></div>
          </aside>
        </div>
      </form>
    </div>
  );
}
