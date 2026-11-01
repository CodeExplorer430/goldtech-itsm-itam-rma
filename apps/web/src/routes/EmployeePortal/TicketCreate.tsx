import React, { useState } from "react";
import { useNavigate, Link } from "react-router-dom";
import { Sparkles, ArrowLeft, Send, AlertTriangle, CheckCircle2 } from "lucide-react";
import { useAuth } from "../../lib/auth-context";
import { simulateAiTicketRefinement } from "../../lib/dev-fixtures";
import { AiDraftLanguage, AiDraftResponse } from "../../lib/types";
import { Button } from "../../components/ui/Button";
import { Modal } from "../../components/ui/Modal";
import { Alert } from "../../components/ui/Alert";

export const TicketCreate: React.FC = () => {
  const navigate = useNavigate();
  const { session } = useAuth();

  const [title, setTitle] = useState("");
  const [category, setCategory] = useState("Hardware");
  const [priority, setPriority] = useState<"Low" | "Medium" | "High" | "Urgent">("Medium");
  const [description, setDescription] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  // AI Refinement State
  const [aiLanguage, setAiLanguage] = useState<AiDraftLanguage>("en");
  const [isAiLoading, setIsAiLoading] = useState(false);
  const [aiModalOpen, setAiModalOpen] = useState(false);
  const [aiDraft, setAiDraft] = useState<AiDraftResponse | null>(null);
  const [editableRefinedDesc, setEditableRefinedDesc] = useState("");

  const handleAiRefine = async () => {
    if (!description.trim()) {
      setErrorMsg("Please enter a description first before requesting AI refinement.");
      return;
    }
    setErrorMsg(null);
    setIsAiLoading(true);

    try {
      // In production calls POST /api/v1/ai/document-drafts
      // Dev fixture handles safe local simulation preserving domain contract
      const draft = simulateAiTicketRefinement({
        task: "refine_ticket",
        sourceText: description,
        language: aiLanguage,
      });

      setAiDraft(draft);
      setEditableRefinedDesc(draft.refinedDescription || "");
      setAiModalOpen(true);
    } catch {
      setErrorMsg("AI refinement service unavailable. You may proceed with manual entry.");
    } finally {
      setIsAiLoading(false);
    }
  };

  const handleApplyAiRefinement = () => {
    if (aiDraft?.refinedTitle && !title.trim()) {
      setTitle(aiDraft.refinedTitle);
    }
    if (editableRefinedDesc.trim()) {
      setDescription(editableRefinedDesc.trim());
    }
    setAiModalOpen(false);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!title.trim() || !description.trim()) {
      setErrorMsg("Please complete all required fields.");
      return;
    }

    setIsSubmitting(true);
    // Submit ticket to backend (or fixture)
    setTimeout(() => {
      setIsSubmitting(false);
      navigate("/");
    }, 600);
  };

  return (
    <div className="max-w-3xl mx-auto space-y-6">
      <div className="flex items-center gap-4">
        <Link to="/" className="text-slate-400 hover:text-slate-700">
          <ArrowLeft className="h-5 w-5" />
        </Link>
        <div>
          <h1 className="text-2xl font-bold text-slate-900">Submit IT Service Request</h1>
          <p className="text-sm text-slate-500 mt-0.5">
            Describe the technical issue or service needed for your workstation or department.
          </p>
        </div>
      </div>

      {errorMsg && (
        <Alert type="error" title="Input Notice">
          {errorMsg}
        </Alert>
      )}

      <form onSubmit={handleSubmit} className="space-y-6 rounded-2xl border border-slate-200 bg-white p-8 shadow-xs">
        {/* Requester Context Banner */}
        <div className="bg-slate-50 rounded-xl p-4 border border-slate-100 flex flex-wrap items-center justify-between gap-3 text-xs text-slate-600">
          <div>
            <span className="font-semibold text-slate-700">Requester:</span> {session.displayName} ({session.email})
          </div>
          <div>
            <span className="font-semibold text-slate-700">Department:</span> {session.department}
          </div>
          <div>
            <span className="font-semibold text-slate-700">Intake Channel:</span> Employee Portal
          </div>
        </div>

        {/* Title */}
        <div>
          <label htmlFor="ticket-title" className="block text-sm font-semibold text-slate-800 mb-1.5">
            Brief Summary / Title <span className="text-rose-500">*</span>
          </label>
          <input
            id="ticket-title"
            type="text"
            required
            placeholder="e.g. Cannot print delivery receipts from workstation 4"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            className="w-full rounded-xl border border-slate-300 px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900"
          />
        </div>

        {/* Category & Priority */}
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
          <div>
            <label htmlFor="ticket-category" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Category <span className="text-rose-500">*</span>
            </label>
            <select
              id="ticket-category"
              value={category}
              onChange={(e) => setCategory(e.target.value)}
              className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
            >
              <option value="Hardware">Hardware / Workstation</option>
              <option value="Software">Software Application / ERP</option>
              <option value="Network">Network / Wi-Fi / VPN</option>
              <option value="Account">Account Access / Password Reset</option>
              <option value="Printer">Printer / Scanner Peripheral</option>
              <option value="Other">Other Inquiry</option>
            </select>
          </div>

          <div>
            <label htmlFor="ticket-priority" className="block text-sm font-semibold text-slate-800 mb-1.5">
              Urgency Level
            </label>
            <select
              id="ticket-priority"
              value={priority}
              onChange={(e) => setPriority(e.target.value as "Low" | "Medium" | "High" | "Urgent")}
              className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
            >
              <option value="Low">Low — Minor issue, workstation operational</option>
              <option value="Medium">Medium — Workflow slowed, workaround available</option>
              <option value="High">High — Single user completely blocked</option>
              <option value="Urgent">Urgent — Department or critical operation down</option>
            </select>
          </div>
        </div>

        {/* Description & AI Refinement Toolbar */}
        <div>
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 mb-1.5">
            <label htmlFor="ticket-desc" className="block text-sm font-semibold text-slate-800">
              Detailed Description <span className="text-rose-500">*</span>
            </label>

            {/* AI Refinement Actions */}
            <div className="flex items-center gap-2">
              <span className="text-xs text-slate-500">Draft Language:</span>
              <div className="inline-flex rounded-lg border border-slate-200 p-0.5 bg-slate-50">
                <button
                  type="button"
                  onClick={() => setAiLanguage("en")}
                  className={`px-2 py-1 text-xs font-medium rounded-md transition-colors cursor-pointer ${
                    aiLanguage === "en" ? "bg-white text-slate-900 shadow-2xs" : "text-slate-600 hover:text-slate-900"
                  }`}
                >
                  English
                </button>
                <button
                  type="button"
                  onClick={() => setAiLanguage("fil")}
                  className={`px-2 py-1 text-xs font-medium rounded-md transition-colors cursor-pointer ${
                    aiLanguage === "fil" ? "bg-white text-slate-900 shadow-2xs" : "text-slate-600 hover:text-slate-900"
                  }`}
                >
                  Taglish
                </button>
              </div>

              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={handleAiRefine}
                isLoading={isAiLoading}
                className="gap-1.5 border-indigo-200 text-indigo-700 hover:bg-indigo-50"
              >
                <Sparkles className="h-3.5 w-3.5 text-indigo-600" />
                <span>Refine with AI</span>
              </Button>
            </div>
          </div>

          <textarea
            id="ticket-desc"
            required
            rows={5}
            placeholder="Include device service tags, exact error messages, steps to reproduce, or physical location..."
            value={description}
            onChange={(e) => setDescription(e.target.value)}
            className="w-full rounded-xl border border-slate-300 p-4 text-sm leading-relaxed focus:border-slate-900 focus:outline-none focus:ring-1 focus:ring-slate-900 font-sans"
          />
          <p className="mt-1.5 text-xs text-slate-600">
            AI refinement is optional assistance. The assistant will never automatically submit or overwrite without your confirmation.
          </p>
        </div>

        {/* Action Buttons */}
        <div className="flex items-center justify-end gap-3 pt-4 border-t border-slate-100">
          <Link to="/">
            <Button type="button" variant="outline">
              Cancel
            </Button>
          </Link>
          <Button type="submit" variant="primary" isLoading={isSubmitting} className="gap-2">
            <Send className="h-4 w-4" />
            <span>Submit Ticket</span>
          </Button>
        </div>
      </form>

      {/* AI Refinement Review Modal */}
      <Modal
        isOpen={aiModalOpen}
        onClose={() => setAiModalOpen(false)}
        title="Review Proposed AI Refinement"
        description="The AI assistant proposes the following structured description. You must review and approve before applying."
        maxWidth="xl"
      >
        <div className="space-y-4">
          <Alert type="info" title="Human Review Guardrail">
            AI text is an advisory draft. Diagnostics, hardware replacement decisions, or factual alterations must not be inferred.
          </Alert>

          {aiDraft?.warnings && aiDraft.warnings.length > 0 && (
            <div className="rounded-lg bg-amber-50 p-3 border border-amber-200 text-xs text-amber-900 flex items-start gap-2">
              <AlertTriangle className="h-4 w-4 text-amber-600 shrink-0 mt-0.5" />
              <div>{aiDraft.warnings.join(" ")}</div>
            </div>
          )}

          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div>
              <span className="block text-xs font-bold uppercase tracking-wider text-slate-500 mb-1">
                Your Original Input
              </span>
              <div className="rounded-xl border border-slate-200 bg-slate-50 p-3 text-xs text-slate-700 whitespace-pre-wrap max-h-56 overflow-y-auto">
                {description}
              </div>
            </div>

            <div>
              <span className="block text-xs font-bold uppercase tracking-wider text-indigo-700 mb-1">
                Proposed Refinement ({aiLanguage === "fil" ? "Taglish" : "English"})
              </span>
              <textarea
                rows={7}
                value={editableRefinedDesc}
                onChange={(e) => setEditableRefinedDesc(e.target.value)}
                className="w-full rounded-xl border border-indigo-200 bg-indigo-50/30 p-3 text-xs text-slate-900 focus:outline-none focus:ring-1 focus:ring-indigo-600"
              />
            </div>
          </div>

          <div className="flex items-center justify-end gap-3 pt-3 border-t border-slate-100">
            <Button variant="ghost" size="sm" onClick={() => setAiModalOpen(false)}>
              Keep Original
            </Button>
            <Button variant="primary" size="sm" onClick={handleApplyAiRefinement} className="gap-1.5">
              <CheckCircle2 className="h-4 w-4" />
              <span>Apply Refinement to Form</span>
            </Button>
          </div>
        </div>
      </Modal>
    </div>
  );
};
