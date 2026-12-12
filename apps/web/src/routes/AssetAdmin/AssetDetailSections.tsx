import React from "react";
import { Clock, FileText, Layers, UserCheck, Wrench } from "lucide-react";
import {
  AssetEvent,
  AssetInspection,
  AssetTechnicalReport,
  AssetView,
  ComponentChange,
  DirectoryEntry,
  InstalledComponentView,
} from "../../lib/types";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";
import { UserDirectoryPicker } from "../../components/common/UserDirectoryPicker";

export const AssetCustodyForms: React.FC<{
  isAssetAdmin: boolean;
  isSupervisor: boolean;
  custodyUserId: string;
  custodyNote: string;
  isSubmittingCustody: boolean;
  onCustodyUserIdChange: (v: string) => void;
  onCustodyNoteChange: (v: string) => void;
  onSubmitCustody: (e: React.FormEvent) => void;
  techAssignId: string;
  selectedTechEntry: DirectoryEntry | null;
  techAssignNote: string;
  isSubmittingTech: boolean;
  onTechAssignChange: (id: string, entry: DirectoryEntry | null) => void;
  onTechAssignNoteChange: (v: string) => void;
  onSubmitTech: (e: React.FormEvent) => void;
}> = ({
  isAssetAdmin,
  isSupervisor,
  custodyUserId,
  custodyNote,
  isSubmittingCustody,
  onCustodyUserIdChange,
  onCustodyNoteChange,
  onSubmitCustody,
  techAssignId,
  selectedTechEntry,
  techAssignNote,
  isSubmittingTech,
  onTechAssignChange,
  onTechAssignNoteChange,
  onSubmitTech,
}) => (
  <>
    {isAssetAdmin && (
      <form
        onSubmit={onSubmitCustody}
        className="rounded-lg border border-border-default bg-canvas p-3.5 space-y-2.5 print:hidden"
      >
        <div className="flex items-center gap-1.5 text-xs font-semibold text-text-primary">
          <UserCheck className="h-3.5 w-3.5 text-brand-primary" />
          <span>Transfer Custody</span>
        </div>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
          <div>
            <label
              htmlFor="custody-user-id"
              className="block text-3xs font-semibold text-text-primary mb-1"
            >
              New Custodian Account ID (leave blank for stock)
            </label>
            <input
              id="custody-user-id"
              type="text"
              placeholder="Account ID or leave blank for stock"
              value={custodyUserId}
              onChange={(e) => onCustodyUserIdChange(e.target.value)}
              className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs font-mono text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
          <div>
            <label
              htmlFor="custody-note"
              className="block text-3xs font-semibold text-text-primary mb-1"
            >
              Transfer Note
            </label>
            <input
              id="custody-note"
              type="text"
              maxLength={2000}
              placeholder="Handover context or department note..."
              value={custodyNote}
              onChange={(e) => onCustodyNoteChange(e.target.value)}
              className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>
        <div className="flex justify-end">
          <Button
            type="submit"
            variant="primary"
            size="sm"
            isLoading={isSubmittingCustody}
            className="bg-brand-primary"
          >
            Save Custody Transfer
          </Button>
        </div>
      </form>
    )}

    {isSupervisor && (
      <form
        onSubmit={onSubmitTech}
        className="rounded-lg border border-border-default bg-canvas p-3.5 space-y-2.5 print:hidden"
      >
        <div className="flex items-center gap-1.5 text-xs font-semibold text-text-primary">
          <Wrench className="h-3.5 w-3.5 text-brand-primary" />
          <span>Assign Technician</span>
        </div>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
          <UserDirectoryPicker
            id="asset-tech-id"
            kind="technicians"
            label="Assigned technician"
            value={techAssignId}
            selectedEntry={selectedTechEntry}
            onChange={onTechAssignChange}
            allowClear={true}
            helperText="Clear selection to unassign the technician."
          />
          <div>
            <label
              htmlFor="asset-tech-note"
              className="block text-xs font-semibold text-text-primary mb-1.5"
            >
              Assignment Note
            </label>
            <input
              id="asset-tech-note"
              type="text"
              maxLength={2000}
              placeholder="Inspection or service assignment note..."
              value={techAssignNote}
              onChange={(e) => onTechAssignNoteChange(e.target.value)}
              className="w-full rounded-md border border-border-default bg-surface-pure px-2.5 py-1.5 text-xs text-text-primary placeholder:text-text-secondary/70 focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>
        <div className="flex justify-end">
          <Button
            type="submit"
            variant="outline"
            size="sm"
            isLoading={isSubmittingTech}
          >
            Update Technician Assignment
          </Button>
        </div>
      </form>
    )}
  </>
);

export const AssetTechnicalPanels: React.FC<{
  components: InstalledComponentView[];
  inspections: AssetInspection[];
  componentChanges: ComponentChange[];
  history: AssetEvent[];
}> = ({ components, inspections, componentChanges, history }) => (
  <>
    {/* Installed Components */}
    <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        <Layers className="h-3.5 w-3.5" />
        <span>Installed Components ({components.length})</span>
      </h2>
      {components.length === 0 ? (
        <p className="text-3xs text-text-secondary">No active component installations recorded.</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-left text-xs">
            <thead>
              <tr className="border-b border-border-default text-3xs uppercase text-text-secondary">
                <th className="py-1.5 pr-3">Slot</th>
                <th className="py-1.5 pr-3">Category</th>
                <th className="py-1.5 pr-3">Serial</th>
                <th className="py-1.5">Installed</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border-default">
              {components.map((comp) => (
                <tr key={comp.installationId}>
                  <td className="py-2 pr-3 font-mono font-semibold text-brand-primary">
                    {comp.slot}
                  </td>
                  <td className="py-2 pr-3 text-text-primary">{comp.category}</td>
                  <td className="py-2 pr-3 font-mono text-3xs text-text-secondary">
                    {comp.serialNumber || "—"}
                  </td>
                  <td className="py-2 text-3xs text-text-secondary">
                    {new Date(comp.installedAt).toLocaleDateString()}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>

    {/* Inspections & Component Changes */}
    <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        <Clock className="h-3.5 w-3.5" />
        <span>
          Inspections ({inspections.length}) &amp; Component Changes ({componentChanges.length})
        </span>
      </h2>

      <div className="space-y-2">
        <h3 className="text-3xs font-bold uppercase text-text-secondary">Inspections</h3>
        {inspections.length === 0 ? (
          <p className="text-3xs text-text-secondary">No technical inspections recorded.</p>
        ) : (
          <div className="space-y-1.5">
            {inspections.map((insp) => (
              <div
                key={insp.id}
                className="rounded-md border border-border-default bg-canvas p-2.5 text-xs space-y-1"
              >
                <div className="flex items-center justify-between gap-2">
                  <Badge variant="info">{insp.conditionObserved}</Badge>
                  <span className="text-3xs text-text-secondary font-mono">
                    {new Date(insp.at).toLocaleString()}
                  </span>
                </div>
                <p className="text-text-primary">{insp.observation}</p>
              </div>
            ))}
          </div>
        )}
      </div>

      <div className="space-y-2 pt-2 border-t border-border-default">
        <h3 className="text-3xs font-bold uppercase text-text-secondary">
          Component Change Log
        </h3>
        {componentChanges.length === 0 ? (
          <p className="text-3xs text-text-secondary">No component changes recorded.</p>
        ) : (
          <div className="space-y-1.5">
            {componentChanges.map((chg) => (
              <div
                key={chg.id}
                className="rounded-md border border-border-default bg-canvas p-2.5 text-xs space-y-1"
              >
                <div className="flex items-center justify-between text-3xs text-text-secondary font-mono">
                  <span>Change #{chg.id}</span>
                  <span>{new Date(chg.at).toLocaleString()}</span>
                </div>
                <p className="text-text-primary">{chg.notes}</p>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>

    {/* Audit History */}
    <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
      <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
        <FileText className="h-3.5 w-3.5" />
        <span>Equipment History ({history.length})</span>
      </h2>
      {history.length === 0 ? (
        <p className="text-3xs text-text-secondary">No custody or lifecycle events recorded.</p>
      ) : (
        <div className="space-y-2 border-l-2 border-border-default pl-3 ml-1.5">
          {history.map((ev) => (
            <div key={ev.id} className="text-xs space-y-0.5">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-semibold text-brand-primary">{ev.action}</span>
                <span className="font-mono text-3xs text-text-secondary">
                  v{ev.version} &middot; {new Date(ev.at).toLocaleString()}
                </span>
              </div>
              {ev.note && (
                <p className="text-3xs text-text-primary bg-canvas p-1.5 rounded border border-border-default">
                  {ev.note}
                </p>
              )}
            </div>
          ))}
        </div>
      )}
    </div>
  </>
);

export const AssetSidebarCards: React.FC<{
  asset: AssetView;
  isAssetAdmin: boolean;
  validToken: string | null;
  qrDataUrl: string;
  technicalReport: AssetTechnicalReport | null;
  technicalNotice: string | null;
  componentsCount: number;
  inspectionsCount: number;
  changesCount: number;
}> = ({
  asset,
  isAssetAdmin,
  validToken,
  qrDataUrl,
  technicalReport,
  technicalNotice,
  componentsCount,
  inspectionsCount,
  changesCount,
}) => (
  <div className="space-y-4">
    {/* QR Label Card */}
    <div className="rounded-xl border-2 border-border-default bg-surface-pure p-5 space-y-4 text-center print:bg-white print:text-black print:border-black print:shadow-none">
      <div className="border-b border-border-default pb-3 print:border-black">
        <span className="text-3xs font-black tracking-widest text-brand-primary uppercase block">
          Goldtech International Distributors
        </span>
        <span className="text-3xs text-text-secondary uppercase tracking-wider">
          Company Equipment
        </span>
      </div>

      {validToken ? (
        <>
          <div className="flex justify-center py-1">
            {qrDataUrl ? (
              <img
                src={qrDataUrl}
                alt={`QR code for ${asset.serviceTag}`}
                className="w-40 h-40 border border-border-default p-1 bg-white print:border-black"
              />
            ) : (
              <div className="w-40 h-40 flex items-center justify-center bg-canvas text-3xs text-text-secondary">
                Rendering QR...
              </div>
            )}
          </div>

          <div className="space-y-1">
            <div className="font-mono text-base font-extrabold text-text-primary tracking-wider tabular-nums">
              {asset.serviceTag}
            </div>
            <div className="text-3xs text-text-secondary">{asset.description}</div>
          </div>

          <div className="border-t border-border-default pt-3 text-3xs text-text-secondary print:border-black leading-tight">
            Equipment Label Code:
            <div className="font-mono text-3xs break-all mt-0.5 text-text-primary/80">
              {validToken}
            </div>
          </div>
        </>
      ) : (
        <div className="py-6 space-y-2 text-center">
          <div className="font-mono text-base font-extrabold text-text-primary tracking-wider tabular-nums">
            {asset.serviceTag}
          </div>
          <p className="text-3xs text-text-secondary leading-relaxed">
            {isAssetAdmin
              ? "No printable QR code was returned for this equipment."
              : "QR label printing is limited to equipment administrators."}
          </p>
        </div>
      )}
    </div>

    {/* Printable Technical Report Summary & Blank Physical Signatures */}
    <div className="rounded-xl border-2 border-border-default bg-surface-pure p-5 space-y-3 print:bg-white print:text-black print:border-black print:shadow-none">
      <div className="border-b border-border-default pb-2 print:border-black">
        <span className="text-3xs font-bold uppercase tracking-wider text-brand-primary block">
          Technical Report Snapshot
        </span>
        <span className="text-3xs text-text-secondary">
          {technicalReport
            ? `Record version v${technicalReport.sourceAssetVersion} · Generated ${new Date(technicalReport.generatedAt).toLocaleString()}`
            : `Record version v${asset.version}`}
        </span>
      </div>

      {technicalNotice && (
        <p className="text-3xs text-text-secondary print:hidden">{technicalNotice}</p>
      )}

      <div className="text-xs space-y-1.5">
        <div className="flex justify-between">
          <span className="text-text-secondary">Components</span>
          <span className="font-mono font-semibold tabular-nums">
            {technicalReport
              ? technicalReport.currentComponents.items.length
              : componentsCount}
          </span>
        </div>
        <div className="flex justify-between">
          <span className="text-text-secondary">Inspections</span>
          <span className="font-mono font-semibold tabular-nums">
            {technicalReport
              ? technicalReport.inspections.items.length
              : inspectionsCount}
          </span>
        </div>
        <div className="flex justify-between">
          <span className="text-text-secondary">Component Changes</span>
          <span className="font-mono font-semibold tabular-nums">
            {technicalReport
              ? technicalReport.componentChanges.items.length
              : changesCount}
          </span>
        </div>
      </div>

      {/* Blank physical signature lines (outside digital system) */}
      <div className="border-t border-border-default pt-4 print:border-black space-y-4">
        <p className="text-3xs text-text-secondary leading-tight">
          Physical verification and external approvals are executed on printed paper outside the application.
        </p>

        <div className="pt-6 border-b border-border-default print:border-black">
          <span className="text-3xs text-text-secondary block">
            Technician Physical Signature:{" "}
            {technicalReport?.physicalFields.technicianSignature || ""}
          </span>
        </div>
        <div className="pt-6 border-b border-border-default print:border-black">
          <span className="text-3xs text-text-secondary block">
            Requester / Custodian Signature:{" "}
            {technicalReport?.physicalFields.requesterSignature || ""}
          </span>
        </div>
        <div className="pt-6 border-b border-border-default print:border-black">
          <span className="text-3xs text-text-secondary block">
            External Approval Reference:{" "}
            {technicalReport?.physicalFields.approval || ""}
          </span>
        </div>
      </div>
    </div>
  </div>
);
