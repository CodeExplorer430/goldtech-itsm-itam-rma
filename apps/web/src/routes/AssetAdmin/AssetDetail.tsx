import React, { useState, useEffect } from "react";
import { useParams, Link } from "react-router-dom";
import QRCode from "qrcode";
import {
  ArrowLeft,
  HardDrive,
  Cpu,
  Building,
  MapPin,
  User,
  Clock,
  Printer,
  QrCode,
  ShieldAlert,
  Calendar,
  CheckCircle2,
} from "lucide-react";
import { InternalAsset, AssetStatus } from "../../lib/types";
import { INITIAL_ASSETS } from "../../lib/dev-fixtures";
import { apiClient, ApiError } from "../../lib/api-client";
import { Badge } from "../../components/ui/Badge";
import { Button } from "../../components/ui/Button";

export const AssetDetail: React.FC = () => {
  const { id } = useParams<{ id: string }>();

  const [asset, setAsset] = useState<InternalAsset | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isUsingDevMock, setIsUsingDevMock] = useState(false);
  const [qrDataUrl, setQrDataUrl] = useState<string>("");
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  useEffect(() => {
    async function fetchAsset() {
      if (!id) return;
      setIsLoading(true);
      setErrorMessage(null);

      try {
        const res = await apiClient<InternalAsset>(`/api/v1/assets/${id}`);
        setAsset(res.data);
        setIsUsingDevMock(false);
      } catch (err) {
        // Fall back to fixture lookup
        const fallback = INITIAL_ASSETS.find((a) => a.id === id || a.serviceTag === id);
        if (fallback) {
          setAsset(fallback);
          setIsUsingDevMock(true);
        } else {
          setErrorMessage(`Asset "${id}" not found.`);
        }
      } finally {
        setIsLoading(false);
      }
    }

    fetchAsset();
  }, [id]);

  useEffect(() => {
    if (asset?.opaqueToken) {
      QRCode.toDataURL(`gtq://asset/${asset.opaqueToken}`, {
        width: 180,
        margin: 1,
        color: { dark: "#000000", light: "#ffffff" },
      })
        .then(setQrDataUrl)
        .catch(() => setQrDataUrl(""));
    }
  }, [asset?.opaqueToken]);

  const handlePrint = () => {
    window.print();
  };

  const getStatusBadge = (status: AssetStatus) => {
    switch (status) {
      case "InService":
        return <Badge variant="success">In Service</Badge>;
      case "InRepair":
        return <Badge variant="warning">In Repair</Badge>;
      case "Reserved":
        return <Badge variant="info">Reserved</Badge>;
      case "Decommissioned":
        return <Badge variant="neutral">Decommissioned</Badge>;
      default:
        return <Badge variant="default">{status}</Badge>;
    }
  };

  if (isLoading) {
    return (
      <div className="py-16 text-center">
        <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
        <p className="mt-2 text-xs text-text-secondary">Loading asset details...</p>
      </div>
    );
  }

  if (!asset) {
    return (
      <div className="max-w-md mx-auto py-16 text-center space-y-3">
        <ShieldAlert className="h-10 w-10 text-status-danger mx-auto" />
        <h2 className="text-base font-bold text-text-primary">Asset Not Found</h2>
        <p className="text-xs text-text-secondary">{errorMessage || `No asset found with identifier ${id}.`}</p>
        <Link to="/assets">
          <Button variant="outline" size="sm">
            Return to Asset Catalog
          </Button>
        </Link>
      </div>
    );
  }

  return (
    <div className="max-w-4xl mx-auto space-y-4">
      {/* Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
        <div className="flex items-center gap-3">
          <Link to="/assets" className="text-text-secondary hover:text-text-primary print:hidden">
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <div className="flex items-center gap-2">
              <span className="font-mono text-lg font-bold text-brand-primary">{asset.serviceTag}</span>
              {getStatusBadge(asset.status)}
              <span className="text-3xs text-brand-primary bg-brand-primary/10 border border-brand-primary/20 px-2 py-0.5 rounded-full font-bold">
                Stitch W-A2
              </span>
            </div>
            <p className="text-xs text-text-secondary">
              {asset.makeModel} &bull; Serial: <span className="font-mono">{asset.serialNumber}</span>
            </p>
          </div>
        </div>

        <div className="flex items-center gap-2 print:hidden">
          <Button variant="outline" size="sm" onClick={handlePrint} className="gap-1.5">
            <Printer className="h-3.5 w-3.5" />
            <span>Print Label Card</span>
          </Button>
        </div>
      </div>

      {isUsingDevMock && (
        <div className="rounded-lg border border-status-warning/30 bg-brand-gold-soft p-3 text-xs text-text-primary flex items-start gap-2 shadow-2xs print:hidden">
          <ShieldAlert className="h-4 w-4 text-status-warning shrink-0 mt-0.5" />
          <div className="text-3xs text-text-secondary leading-relaxed">
            <strong className="text-text-primary">Preview Fixture:</strong> Displaying validated local record for {asset.serviceTag}. Server GET /api/v1/assets/:id is scheduled for Milestone C.
          </div>
        </div>
      )}

      {/* Main Grid */}
      <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
        {/* Left Column: Specifications & Custody */}
        <div className="md:col-span-2 space-y-4">
          {/* Hardware Specs Card */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <Cpu className="h-3.5 w-3.5" />
              <span>Hardware Specifications</span>
            </h2>

            <div className="grid grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Category</span>
                <span className="font-medium text-text-primary">{asset.assetType}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Manufacturer / Model</span>
                <span className="font-medium text-text-primary">{asset.makeModel}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">OEM Serial Number</span>
                <span className="font-mono font-medium text-text-primary">{asset.serialNumber}</span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Registration Date</span>
                <span className="text-text-primary">{new Date(asset.registeredAt).toLocaleDateString()}</span>
              </div>

              {Object.entries(asset.specifications || {}).map(([key, val]) => (
                <div key={key}>
                  <span className="block text-3xs text-text-secondary">{key}</span>
                  <span className="font-medium text-text-primary">{val}</span>
                </div>
              ))}
            </div>
          </div>

          {/* Custody and Location Card */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <Building className="h-3.5 w-3.5" />
              <span>Custody & Location</span>
            </h2>

            <div className="grid grid-cols-2 gap-3 text-xs">
              <div>
                <span className="block text-3xs text-text-secondary">Current Custodian</span>
                <span className="font-medium text-text-primary">
                  {asset.assignedToUser || <span className="text-text-secondary italic">Unassigned Stock</span>}
                </span>
              </div>
              <div>
                <span className="block text-3xs text-text-secondary">Operating Department</span>
                <span className="font-medium text-text-primary">{asset.assignedDepartment}</span>
              </div>
              <div className="col-span-2">
                <span className="block text-3xs text-text-secondary">Physical Station / Room</span>
                <span className="font-medium text-text-primary flex items-center gap-1 mt-0.5">
                  <MapPin className="h-3.5 w-3.5 text-text-secondary" />
                  <span>{asset.location}</span>
                </span>
              </div>
            </div>
          </div>

          {/* Maintenance & Inspection History */}
          <div className="rounded-xl border border-border-default bg-surface-pure p-5 shadow-2xs space-y-3">
            <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-2">
              <Clock className="h-3.5 w-3.5" />
              <span>Inspection & Maintenance Log</span>
            </h2>

            <div className="text-xs space-y-2">
              <div className="flex items-center justify-between py-1.5 border-b border-border-default/50">
                <div className="flex items-center gap-2">
                  <CheckCircle2 className="h-3.5 w-3.5 text-status-success" />
                  <span className="font-medium text-text-primary">Physical Field Verification</span>
                </div>
                <span className="text-3xs text-text-secondary">
                  {asset.lastInspectionDate ? new Date(asset.lastInspectionDate).toLocaleString() : "Pending Inspection"}
                </span>
              </div>
              <p className="text-3xs text-text-secondary">
                Inspections are performed on-site using the Goldtech Android Companion and synchronized to this record.
              </p>
            </div>
          </div>
        </div>

        {/* Right Column: Printable QR Label Card */}
        <div>
          <div className="rounded-xl border-2 border-border-default bg-white p-5 shadow-2xs space-y-4 text-center print:border-black print:shadow-none">
            <div className="border-b border-border-default pb-3 print:border-black">
              <span className="text-3xs font-black tracking-widest text-brand-primary uppercase block">
                Goldtech International Distributors
              </span>
              <span className="text-3xs text-text-secondary uppercase tracking-wider">Internal IT Asset</span>
            </div>

            <div className="flex justify-center py-2">
              {qrDataUrl ? (
                <img
                  src={qrDataUrl}
                  alt={`QR code for ${asset.serviceTag}`}
                  className="w-44 h-44 border border-border-default p-1 bg-white print:border-black"
                />
              ) : (
                <div className="w-44 h-44 flex items-center justify-center bg-canvas text-3xs text-text-secondary">
                  Generating QR...
                </div>
              )}
            </div>

            <div className="space-y-1">
              <div className="font-mono text-base font-extrabold text-text-primary tracking-wider">
                {asset.serviceTag}
              </div>
              <div className="text-3xs font-mono text-text-secondary">{asset.serialNumber}</div>
              <div className="text-3xs text-text-secondary">{asset.makeModel}</div>
            </div>

            <div className="border-t border-border-default pt-3 text-3xs text-text-secondary print:border-black leading-tight">
              Opaque Reference:
              <div className="font-mono text-3xs break-all mt-0.5 text-text-primary/70">{asset.opaqueToken}</div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
};
