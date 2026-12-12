import React, { useEffect, useState } from "react";
import { UserCog } from "lucide-react";
import { DirectoryEntry } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { UserDirectoryPicker } from "../../components/common/UserDirectoryPicker";

interface TicketAssignCardProps {
  ticketId: string;
  currentTechnicianId: string | null;
  isSubmitting: boolean;
  onAssign: (commandUrl: string, body: { technicianId: string; text: string | null }) => Promise<boolean>;
}

export const TicketAssignCard: React.FC<TicketAssignCardProps> = ({
  ticketId,
  currentTechnicianId,
  isSubmitting,
  onAssign,
}) => {
  const [technicianId, setTechnicianId] = useState(currentTechnicianId ?? "");
  const [selectedTech, setSelectedTech] = useState<DirectoryEntry | null>(null);
  const [handoverNote, setHandoverNote] = useState("");

  useEffect(() => {
    setTechnicianId(currentTechnicianId ?? "");
  }, [currentTechnicianId]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedTech = technicianId.trim();
    if (!trimmedTech) return;
    const ok = await onAssign(`/api/v1/tickets/${ticketId}/assign`, {
      technicianId: trimmedTech,
      text: handoverNote.trim() || null,
    });
    if (ok) {
      setHandoverNote("");
    }
  };

  return (
    <form
      onSubmit={handleSubmit}
      className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3"
    >
      <div className="flex items-center gap-1.5 border-b border-border-default pb-2">
        <UserCog className="h-4 w-4 text-brand-primary" aria-hidden="true" />
        <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary">
          Assign or hand over job
        </h2>
      </div>

      <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
        <UserDirectoryPicker
          id="ticket-assign-technician"
          kind="technicians"
          label="Technician"
          value={technicianId}
          selectedEntry={selectedTech}
          onChange={(nextId, entry) => {
            setTechnicianId(nextId);
            setSelectedTech(entry);
          }}
          required
          allowClear={false}
          helperText="Choose an enabled technician to assign or hand over this request."
        />

        <div>
          <label
            htmlFor="ticket-assign-note"
            className="block text-xs font-semibold text-text-primary mb-1.5"
          >
            Handover note (optional)
          </label>
          <input
            id="ticket-assign-note"
            type="text"
            maxLength={1000}
            placeholder="Add context for the assigned technician..."
            value={handoverNote}
            onChange={(e) => setHandoverNote(e.target.value)}
            className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
          />
          <p className="text-3xs text-text-secondary mt-1.5">
            Handover notes stay internal to technical staff.
          </p>
        </div>
      </div>

      <div className="flex justify-end">
        <Button
          type="submit"
          variant="primary"
          size="sm"
          disabled={!technicianId.trim()}
          isLoading={isSubmitting}
          className="bg-brand-primary"
        >
          {currentTechnicianId ? "Hand over job" : "Assign technician"}
        </Button>
      </div>
    </form>
  );
};
