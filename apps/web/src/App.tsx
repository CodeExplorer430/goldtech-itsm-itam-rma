import { useState } from "react";
import { checkApiHealth } from "./lib/api";

export default function App() {
  const [health, setHealth] = useState("Not checked");
  const [pending, setPending] = useState(false);

  async function checkHealth() {
    setPending(true);
    try {
      const result = await checkApiHealth();
      setHealth(`${result.service}: ${result.status} (${result.phase})`);
    } catch {
      setHealth("API not reachable. Check your development certificate and API URL.");
    } finally {
      setPending(false);
    }
  }

  return (
    <main className="min-h-screen bg-slate-50 px-6 py-16 text-slate-900">
      <section className="mx-auto max-w-3xl rounded-xl border border-slate-200 bg-white p-8 shadow-sm">
        <p className="mb-3 text-sm font-semibold tracking-widest text-slate-600 uppercase">Goldtech ITSM · ITAM · RMA</p>
        <h1 className="text-3xl font-semibold">Service Portal — engineering bootstrap</h1>
        <p className="mt-4 text-slate-600">
          Employee ticket intake and IT-restricted asset/RMA administration will be implemented from approved specifications.
          This screen has no authentication or business features yet.
        </p>
        <div className="mt-8 flex flex-wrap items-center gap-4">
          <button className="rounded-lg bg-slate-900 px-5 py-3 text-white disabled:opacity-50" onClick={checkHealth} disabled={pending} type="button">
            {pending ? "Checking…" : "Check local API health"}
          </button>
          <span role="status" aria-live="polite" className="text-sm text-slate-600">{health}</span>
        </div>
      </section>
    </main>
  );
}
