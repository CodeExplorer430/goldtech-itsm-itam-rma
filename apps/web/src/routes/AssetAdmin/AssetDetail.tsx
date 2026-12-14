import React, { useState, useEffect, useCallback, useRef } from "react";
import { useParams, Link } from "react-router-dom";
import QRCode from "qrcode";
import {
  ArrowLeft,
  Cpu,
  Building,
  MapPin,
  Printer,
  ShieldAlert,
  CheckCircle2,
  AlertCircle,
  RefreshCw,
} from "lucide-react";
import {
  AssetEvent,
  AssetHistoryPage,
  AssetInspection,
  AssetTechnicalReport,
  AssetView,
  AssignAssetTechnician,
  ComponentChange,
  ComponentChangePage,
  ComponentPage,
  DirectoryEntry,
  InspectionPage,
  InstalledComponentView,
  TransferCustody,
} from "../../lib/types";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  isValidQrToken,
  isValidUuid,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Badge } from "../../components/ui/Badge";
import { Button, buttonVariants } from "../../components/ui/Button";
import {
  AssetCustodyForms,
  AssetSidebarCards,
  AssetTechnicalPanels,
} from "./AssetDetailSections";

export const AssetDetail: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { isAssetAdmin, isSupervisor } = useAuth();

  const [asset, setAsset] = useState<AssetView | null>(null);
  const [history, setHistory] = useState<AssetEvent[]>([]);
  const [components, setComponents] = useState<InstalledComponentView[]>([]);
  const [componentChanges, setComponentChanges] = useState<ComponentChange[]>([]);
  const [inspections, setInspections] = useState<AssetInspection[]>([]);
  const [technicalReport, setTechnicalReport] = useState<AssetTechnicalReport | null>(null);
  const [technicalNotice, setTechnicalNotice] = useState<string | null>(null);

  const hasInvalidRouteId = !isValidUuid(id);
  const [isLoading, setIsLoading] = useState(!hasInvalidRouteId);
  const [qrDataUrl, setQrDataUrl] = useState<string>("");
  const [errorMessage, setErrorMessage] = useState<string | null>(
    hasInvalidRouteId ? "Invalid equipment identifier." : null
  );
  const [actionSuccessMsg, setActionSuccessMsg] = useState<string | null>(null);
  const [actionErrorMsg, setActionErrorMsg] = useState<string | null>(null);

  // CustodyTransfer form state (AssetAdmin)
  const [custodyUserId, setCustodyUserId] = useState("");
  const [selectedCustodianEntry, setSelectedCustodianEntry] = useState<DirectoryEntry | null>(null);
  const [custodyNote, setCustodyNote] = useState("");
  const [isSubmittingCustody, setIsSubmittingCustody] = useState(false);
  const pendingCustodyKeyRef = useRef<PendingCommandKeyState | null>(null);

  // TechnicianAssignment form state (Supervisor)
  const [techAssignId, setTechAssignId] = useState("");
  const [selectedTechEntry, setSelectedTechEntry] = useState<DirectoryEntry | null>(null);
  const [techAssignNote, setTechAssignNote] = useState("");
  const [isSubmittingTech, setIsSubmittingTech] = useState(false);
  const pendingTechKeyRef = useRef<PendingCommandKeyState | null>(null);

  const fetchAssetBundle = useCallback(async () => {
    if (!isValidUuid(id)) {
      setAsset(null);
      setErrorMessage("Invalid equipment identifier.");
      setIsLoading(false);
      return;
    }
    const encodedId = encodeURIComponent(id.trim());
    setIsLoading(true);
    setErrorMessage(null);
    setTechnicalNotice(null);

    try {
      const assetRes = await apiClient<AssetView>(`/api/v1/assets/${encodedId}`);
      setAsset(assetRes.data);
      setCustodyUserId(assetRes.data.custodianId ?? "");
      if (!assetRes.data.custodianId) setSelectedCustodianEntry(null);
      setTechAssignId(assetRes.data.technicianId ?? "");

      const [histRes, compRes, changeRes, inspRes, reportRes] = await Promise.allSettled([
        apiClient<AssetHistoryPage>(`/api/v1/assets/${encodedId}/history?limit=25`),
        apiClient<ComponentPage>(`/api/v1/assets/${encodedId}/components?limit=25`),
        apiClient<ComponentChangePage>(`/api/v1/assets/${encodedId}/component-changes?limit=25`),
        apiClient<InspectionPage>(`/api/v1/assets/${encodedId}/inspections?limit=25`),
        apiClient<AssetTechnicalReport>(`/api/v1/assets/${encodedId}/technical-report?limit=25`, {
          version: assetRes.data.version,
        }),
      ]);

      const failedSubSections: string[] = [];
      if (histRes.status === "fulfilled") {
        setHistory(histRes.value.data.items || []);
      } else {
        failedSubSections.push("custody/history");
      }
      if (compRes.status === "fulfilled") {
        setComponents(compRes.value.data.items || []);
      } else {
        failedSubSections.push("installed components");
      }
      if (changeRes.status === "fulfilled") {
        setComponentChanges(changeRes.value.data.items || []);
      } else {
        failedSubSections.push("component changes");
      }
      if (inspRes.status === "fulfilled") {
        setInspections(inspRes.value.data.items || []);
      } else {
        failedSubSections.push("field inspections");
      }
      if (reportRes.status === "fulfilled") {
        setTechnicalReport(reportRes.value.data);
      } else {
        setTechnicalReport(null);
        if (
          reportRes.reason instanceof ApiError &&
          reportRes.reason.status === 404
        ) {
          failedSubSections.push("equipment report (not enabled)");
        } else {
          failedSubSections.push("equipment report");
        }
      }
      if (failedSubSections.length > 0) {
        setTechnicalNotice(
          `Some sections could not be loaded (${failedSubSections.join(", ")}). Main equipment details remain shown.`
        );
      }
    } catch (err) {
      setAsset(null);
      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage("This equipment record was not found or is not accessible to your account.");
        } else if (err.status === 403) {
          setErrorMessage(
            formatApiError(err, "You do not have permission to view this equipment record.")
          );
        } else if (err.status === 401) {
          setErrorMessage("Your session expired. Please sign in again.");
        } else {
          setErrorMessage(formatApiError(err, "Could not load this equipment record."));
        }
      } else {
        setErrorMessage("Could not reach the server to load this equipment record.");
      }
    } finally {
      setIsLoading(false);
    }
  }, [id]);

  useEffect(() => {
    fetchAssetBundle();
  }, [fetchAssetBundle]);

  useEffect(() => {
    const token = isAssetAdmin && isValidQrToken(asset?.qrToken) ? asset.qrToken : null;
    if (!token) {
      setQrDataUrl("");
      return;
    }

    QRCode.toDataURL(`gtq://asset/${token}`, {
      width: 180,
      margin: 1,
      color: { dark: "#000000", light: "#ffffff" },
    })
      .then(setQrDataUrl)
      .catch(() => setQrDataUrl(""));
  }, [asset?.qrToken, isAssetAdmin]);

  const handleCustodyTransfer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!asset) return;
    setActionErrorMsg(null);
    setActionSuccessMsg(null);

    const payload: TransferCustody = {
      userId: custodyUserId.trim() ? custodyUserId.trim() : null,
      note: custodyNote.trim() ? custodyNote.trim() : null,
    };

    const url = `/api/v1/assets/${encodeURIComponent(asset.id)}/custody`;
    const fingerprint = buildCommandFingerprint(url, asset.version, payload);
    const keyState = resolvePendingCommandKey(pendingCustodyKeyRef.current, fingerprint);
    pendingCustodyKeyRef.current = keyState;

    setIsSubmittingCustody(true);
    try {
      await apiClient<AssetView>(url, {
        method: "POST",
        version: asset.version,
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingCustodyKeyRef.current = null;
      setCustodyNote("");
      setActionSuccessMsg("Asset custody updated.");
      await fetchAssetBundle();
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingCustodyKeyRef.current = null;
      }
      setActionErrorMsg(formatApiError(err, "Custody transfer failed."));
    } finally {
      setIsSubmittingCustody(false);
    }
  };

  const handleTechnicianAssignment = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!asset) return;
    setActionErrorMsg(null);
    setActionSuccessMsg(null);

    const payload: AssignAssetTechnician = {
      technicianId: techAssignId.trim() ? techAssignId.trim() : null,
      note: techAssignNote.trim() ? techAssignNote.trim() : null,
    };

    const url = `/api/v1/assets/${encodeURIComponent(asset.id)}/technician-assignment`;
    const fingerprint = buildCommandFingerprint(url, asset.version, payload);
    const keyState = resolvePendingCommandKey(pendingTechKeyRef.current, fingerprint);
    pendingTechKeyRef.current = keyState;

    setIsSubmittingTech(true);
    try {
      await apiClient<AssetView>(url, {
        method: "POST",
        version: asset.version,
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingTechKeyRef.current = null;
      setTechAssignNote("");
      setActionSuccessMsg("Assigned technician updated.");
      await fetchAssetBundle();
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingTechKeyRef.current = null;
      }
      setActionErrorMsg(formatApiError(err, "Technician assignment failed."));
    } finally {
      setIsSubmittingTech(false);
    }
  };

  if (isLoading && !asset) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading equipment details...</p>
      </div>
    );
  }

  if (!asset) {
    return (
      <div className="max-w-md py-16 space-y-3">
        <ShieldAlert className="h-10 w-10 text-status-danger" />
        <h2 className="text-base font-bold text-text-primary">Equipment Not Found</h2>
        <p className="text-xs text-text-secondary">
          {errorMessage || "No matching equipment record was found."}
        </p>
        <Link to="/assets" className={buttonVariants({ variant: "outline", size: "sm" })}>
          Back to Equipment List
        </Link>
      </div>
    );
  }

  const validToken = isAssetAdmin && isValidQrToken(asset.qrToken) ? asset.qrToken : null;

  return (
    <div className="w-full space-y-5">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3">
          <Link
            to="/assets"
            aria-label="Back to Asset Catalog"
            className="text-text-secondary hover:text-text-primary print:hidden"
          >
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h1 className="font-mono text-lg font-bold text-brand-primary tabular-nums">
                {asset.serviceTag}
              </h1>
              <Badge variant="info">{asset.condition}</Badge>
              <span className="font-mono text-3xs text-text-secondary tabular-nums">
                Record version v{asset.version}
              </span>
            </div>
            <p className="text-xs text-text-secondary">{asset.description}</p>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2 print:hidden">
          <Button
            variant="ghost"
            size="sm"
            onClick={fetchAssetBundle}
            title="Sync latest state"
            aria-label="Sync latest state"
          >
            <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
          <Button variant="outline" size="sm" onClick={() => window.print()} className="gap-1.5">
            <Printer className="h-3.5 w-3.5" />
            <span>Print Technical Report &amp; Label</span>
          </Button>
        </div>
      </div>

      {actionErrorMsg && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger print:hidden"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{actionErrorMsg}</div>
        </div>
      )}

      {actionSuccessMsg && (
        <div className="flex items-start gap-2 rounded-lg border border-status-success/30 bg-status-success/10 p-3.5 text-xs text-status-success print:hidden">
          <CheckCircle2 className="h-4 w-4 shrink-0 mt-0.5" />
          <div>{actionSuccessMsg}</div>
        </div>
      )}

      {/* Main Grid */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        {/* Left 8 Columns */}
        <div className="lg:col-span-8 space-y-5">
          {/* Core Asset Specifications */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <Cpu className="h-3.5 w-3.5" />
              <span>Hardware Profile &amp; Specifications</span>
            </h2>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Equipment Reference</span>
                <span className="font-mono text-3xs text-text-primary break-all">{asset.id}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Registered</span>
                <span className="text-text-primary">
                  {new Date(asset.createdAt).toLocaleString()}
                </span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Current Condition</span>
                <span className="font-medium text-text-primary">{asset.condition}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Physical Location</span>
                <span className="font-medium text-text-primary flex items-center gap-1">
                  <MapPin className="h-3.5 w-3.5 text-text-secondary shrink-0" />
                  <span>{asset.location}</span>
                </span>
              </div>
              <div className="sm:col-span-2">
                <span className="block text-3xs text-text-secondary mb-1">Specifications</span>
                <div className="rounded-md border border-border-default bg-canvas p-2.5 text-xs text-text-primary whitespace-pre-wrap">
                  {asset.specifications || "No technical specifications recorded."}
                </div>
              </div>
            </div>
          </div>

          {/* Custody & Technician Assignment */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 space-y-4">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <Building className="h-3.5 w-3.5" />
              <span>Custody &amp; Technician Assignment</span>
            </h2>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Current Custodian</span>
                <span className="font-mono text-xs text-text-primary break-all">
                  {asset.custodianId || "Unassigned Stock"}
                </span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Assigned Technician</span>
                <span className="font-mono text-xs text-text-primary break-all">
                  {asset.technicianId || "Unassigned"}
                </span>
              </div>
            </div>

            <AssetCustodyForms
              isAssetAdmin={isAssetAdmin}
              isSupervisor={isSupervisor}
              custodyUserId={custodyUserId}
              selectedCustodianEntry={selectedCustodianEntry}
              custodyNote={custodyNote}
              isSubmittingCustody={isSubmittingCustody}
              onCustodyChange={(nextId, entry) => {
                setCustodyUserId(nextId);
                setSelectedCustodianEntry(entry);
              }}
              onCustodyNoteChange={setCustodyNote}
              onSubmitCustody={handleCustodyTransfer}
              techAssignId={techAssignId}
              selectedTechEntry={selectedTechEntry}
              techAssignNote={techAssignNote}
              isSubmittingTech={isSubmittingTech}
              onTechAssignChange={(nextId, entry) => {
                setTechAssignId(nextId);
                setSelectedTechEntry(entry);
              }}
              onTechAssignNoteChange={setTechAssignNote}
              onSubmitTech={handleTechnicianAssignment}
            />
          </div>

          <AssetTechnicalPanels
            components={components}
            inspections={inspections}
            componentChanges={componentChanges}
            history={history}
          />
        </div>

        <div className="lg:col-span-4">
          <AssetSidebarCards
            asset={asset}
            isAssetAdmin={isAssetAdmin}
            validToken={validToken}
            qrDataUrl={qrDataUrl}
            technicalReport={technicalReport}
            technicalNotice={technicalNotice}
            componentsCount={components.length}
            inspectionsCount={inspections.length}
            changesCount={componentChanges.length}
          />
        </div>
      </div>
    </div>
  );
};
