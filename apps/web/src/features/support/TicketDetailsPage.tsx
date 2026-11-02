import { ArrowLeft, FileImage, Laptop, Send } from "lucide-react";
import { useState } from "react";
import { Link, useParams } from "react-router-dom";
import { PageHeader } from "../../components/PageHeader";
import { Section } from "../../components/Section";
import { StatePanel } from "../../components/StatePanel";
import { Timeline } from "../../components/Timeline";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { Textarea } from "../../components/ui/FormField";
import { supportTickets } from "../prototypeData";

export function TicketDetailsPage() {
  const { ticketId } = useParams();
  const ticket = supportTickets.find((item) => item.id === ticketId);
  const [note, setNote] = useState("");
  const [sent, setSent] = useState(false);

  if (!ticket) return <StatePanel kind="error" title="Request not found" description="This synthetic request does not exist or is not available to the signed-in prototype account." />;

  return (
    <div className="space-y-7">
      <PageHeader
        title={ticket.title}
        description={`Submitted ${ticket.submittedAt}. Technical work is read-only in this employee view.`}
        meta={<><Link className="inline-flex items-center gap-2 text-sm font-semibold text-brand hover:text-brand-hover" to="/support"><ArrowLeft className="size-4" aria-hidden="true" />My Support</Link><Badge tone="brand">{ticket.id}</Badge><Badge>{ticket.status}</Badge></>}
      />

      <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_340px]">
        <div className="space-y-6">
          <Section title="Request progress" description="Only updates appropriate for the requester are shown here.">
            <div className="p-5 sm:p-6"><Timeline items={ticket.updates} /></div>
          </Section>

          <Section title="Original report" description="This text is preserved exactly as it was submitted.">
            <blockquote className="m-5 rounded-xl bg-canvas p-5 text-sm leading-7 text-ink sm:m-6">“{ticket.originalDescription}”</blockquote>
          </Section>

          <Section title="Add information" description="Send new symptoms or context to the responsible support team.">
            <div className="p-5 sm:p-6">
              {sent ? <p className="mb-4 rounded-lg bg-success/10 px-4 py-3 text-sm font-medium text-success" role="status">Prototype update prepared. It was not persisted.</p> : null}
              <label className="sr-only" htmlFor="ticket-note">Additional information</label>
              <Textarea id="ticket-note" value={note} onChange={(event) => setNote(event.target.value)} placeholder="Add requester-visible information without including passwords or private data." />
              <div className="mt-4 flex justify-end"><Button disabled={!note.trim()} onClick={() => { setSent(true); setNote(""); }}><Send className="size-4" aria-hidden="true" />Send update</Button></div>
            </div>
          </Section>
        </div>

        <aside className="space-y-5">
          <Section title="Request summary">
            <dl className="divide-y divide-line px-5 text-sm">
              <div className="flex justify-between gap-4 py-4"><dt className="text-ink-muted">Status</dt><dd className="font-semibold text-ink">{ticket.status}</dd></div>
              <div className="flex justify-between gap-4 py-4"><dt className="text-ink-muted">Category</dt><dd className="text-right font-medium text-ink">{ticket.category}</dd></div>
              <div className="flex justify-between gap-4 py-4"><dt className="text-ink-muted">Priority</dt><dd className="font-medium text-ink">{ticket.priority}</dd></div>
              <div className="flex justify-between gap-4 py-4"><dt className="text-ink-muted">Responsible team</dt><dd className="text-right font-medium text-ink">Support team</dd></div>
            </dl>
          </Section>

          {ticket.affectedAsset ? (
            <Section title="Affected asset">
              <div className="p-5">
                <Link className="flex items-start gap-3 rounded-xl bg-surface-secondary p-4 text-sm font-semibold text-brand hover:bg-brand/10" to="#">
                  <Laptop className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
                  <span>{ticket.affectedAsset}</span>
                </Link>
              </div>
            </Section>
          ) : null}

          <Section title="Attachments">
            <ul className="divide-y divide-line">
              {ticket.attachments.map((attachment) => <li className="flex items-center gap-3 px-5 py-4 text-sm text-ink" key={attachment}><FileImage className="size-5 text-brand" aria-hidden="true" />{attachment}</li>)}
            </ul>
          </Section>
        </aside>
      </div>
    </div>
  );
}
