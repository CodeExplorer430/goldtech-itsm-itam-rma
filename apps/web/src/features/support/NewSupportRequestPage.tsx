import { AlertCircle, ArrowLeft, FileUp, Sparkles, WandSparkles } from "lucide-react";
import { type FormEvent, useState } from "react";
import { Link } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { Field, Input, Select, Textarea } from "../../components/ui/FormField";
import { aiDraft } from "../prototypeData";

type Errors = Partial<Record<"subject" | "category" | "description", string>>;

export function NewSupportRequestPage() {
  const [subject, setSubject] = useState("");
  const [category, setCategory] = useState("");
  const [description, setDescription] = useState(aiDraft.original);
  const [suggestion, setSuggestion] = useState(aiDraft.suggestion);
  const [showAi, setShowAi] = useState(false);
  const [errors, setErrors] = useState<Errors>({});
  const [submitted, setSubmitted] = useState(false);

  function validate() {
    const next: Errors = {};
    if (!subject.trim()) next.subject = "Enter a short subject so support can identify the request.";
    if (!category) next.category = "Choose the category that best matches the request.";
    if (description.trim().length < 20) next.description = "Add at least 20 characters describing what happened and what you already tried.";
    setErrors(next);
    return Object.keys(next).length === 0;
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    setSubmitted(false);
    if (!validate()) return;
    setSubmitted(true);
    window.scrollTo({ top: 0, behavior: "smooth" });
  }

  return (
    <div className="space-y-7">
      <PageHeader title="Create a support request" description="Tell us what is happening in your own words. You can optionally improve the wording before you submit." meta={<Link className="inline-flex items-center gap-2 text-sm font-semibold text-brand hover:text-brand-hover" to="/support"><ArrowLeft className="size-4" aria-hidden="true" />Back to My Support</Link>} />

      {submitted ? (
        <div className="flex items-start gap-3 rounded-2xl bg-success px-5 py-4 text-canvas" role="status">
          <AlertCircle className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
          <p className="text-sm leading-6"><strong>Prototype request prepared.</strong> Your original description remains preserved. No server record was created.</p>
        </div>
      ) : null}

      <form onSubmit={submit} noValidate>
        <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
          <div className="space-y-6">
            <Section title="Request details" description="Required fields are marked by their validation messages if left incomplete.">
              <div className="grid gap-5 p-5 sm:grid-cols-2 sm:p-6">
                <Field className="sm:col-span-2" label="Subject" htmlFor="subject" error={errors.subject}>
                  <Input id="subject" value={subject} onChange={(event) => setSubject(event.target.value)} aria-invalid={Boolean(errors.subject)} aria-describedby={errors.subject ? "subject-error" : undefined} placeholder="Briefly describe what you need help with" />
                </Field>
                <Field label="Category" htmlFor="category" error={errors.category}>
                  <Select id="category" value={category} onChange={(event) => setCategory(event.target.value)} aria-invalid={Boolean(errors.category)} aria-describedby={errors.category ? "category-error" : undefined}>
                    <option value="">Choose a category</option>
                    <option>Hardware</option>
                    <option>Software access</option>
                    <option>Network access</option>
                    <option>Other support</option>
                  </Select>
                </Field>
                <Field label="Affected internal asset" htmlFor="asset" optional hint="Choose an assigned asset only when it is related to this request.">
                  <Select id="asset" defaultValue="">
                    <option value="">No asset selected</option>
                    <option>GT-IT-0027 · Dell OptiPlex 7090</option>
                  </Select>
                </Field>
                <Field className="sm:col-span-2" label="What happened?" htmlFor="description" error={errors.description} hint="Include the symptoms and anything you already tried. Avoid passwords or private information.">
                  <Textarea id="description" value={description} onChange={(event) => setDescription(event.target.value)} aria-invalid={Boolean(errors.description)} aria-describedby={errors.description ? "description-error" : "description-hint"} />
                </Field>
                <div className="sm:col-span-2 flex flex-wrap items-center gap-3">
                  <Button variant="secondary" onClick={() => setShowAi(true)}><WandSparkles className="size-4" aria-hidden="true" />Improve wording</Button>
                  <p className="text-xs leading-5 text-ink-muted">Optional drafting help only. Submission works without it.</p>
                </div>
              </div>
            </Section>

            {showAi ? (
              <Section title="Review the wording suggestion" description="Compare both versions. The suggestion is editable and is never applied automatically." action={<Badge tone="gold"><Sparkles className="mr-1 size-3" aria-hidden="true" />AI-generated draft</Badge>}>
                <div className="grid gap-4 p-5 md:grid-cols-2 sm:p-6">
                  <div className="rounded-xl bg-canvas p-4">
                    <p className="text-xs font-semibold tracking-wide text-ink-muted uppercase">Original report</p>
                    <p className="mt-3 text-sm leading-6 text-ink">{description}</p>
                  </div>
                  <Field label="Suggested wording" htmlFor="ai-suggestion" hint="Edit anything that is incomplete or inaccurate.">
                    <Textarea id="ai-suggestion" value={suggestion} onChange={(event) => setSuggestion(event.target.value)} />
                  </Field>
                </div>
                <div className="flex flex-col gap-4 border-t border-line bg-gold-soft px-5 py-4 sm:flex-row sm:items-center sm:justify-between sm:px-6">
                  <p className="max-w-2xl text-sm leading-6 text-gold-ink"><strong>Verify every detail.</strong> This draft improves wording only; it does not diagnose the issue, save, or submit.</p>
                  <div className="flex shrink-0 gap-2">
                    <Button variant="ghost" onClick={() => setShowAi(false)}>Discard</Button>
                    <Button onClick={() => { setDescription(suggestion); setShowAi(false); }}>Use suggestion</Button>
                  </div>
                </div>
              </Section>
            ) : null}

            <Section title="Attachment" description="Attachment controls are presentation-only until secure upload rules are approved.">
              <div className="p-5 sm:p-6">
                <button type="button" className="flex min-h-32 w-full flex-col items-center justify-center rounded-xl border border-dashed border-brand/35 bg-canvas px-5 text-center text-sm text-ink-muted transition hover:border-brand hover:bg-surface-secondary">
                  <FileUp className="mb-3 size-6 text-brand" aria-hidden="true" />
                  <strong className="text-ink">Choose a diagnostic image or document</strong>
                  <span className="mt-1 text-xs">Do not attach credentials or private information.</span>
                </button>
              </div>
            </Section>
          </div>

          <aside className="space-y-5 xl:sticky xl:top-24 xl:self-start">
            <div className="rounded-2xl bg-brand-strong p-5 text-on-brand shadow-[0_12px_30px_rgba(19,84,143,0.2)]">
              <h2 className="text-lg font-semibold">Before you submit</h2>
              <ul className="mt-4 space-y-3 text-sm leading-6 text-on-brand-muted">
                <li>Describe the observable problem.</li>
                <li>Include only information relevant to support.</li>
                <li>Confirm the selected asset, if any.</li>
              </ul>
              <Button className="mt-6 w-full border-on-brand bg-on-brand text-brand-strong shadow-none hover:border-on-brand hover:bg-on-brand/90" type="submit">Submit support request</Button>
            </div>
            <p className="rounded-xl bg-surface-secondary p-4 text-xs leading-5 text-ink-muted">Prototype mode: submission validates this screen but does not create or persist an operational ticket.</p>
          </aside>
        </div>
      </form>
    </div>
  );
}
