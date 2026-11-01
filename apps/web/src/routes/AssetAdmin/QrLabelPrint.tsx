import React, { useState, useEffect } from "react";
import { useSearchParams, Link } from "react-router-dom";
import { Printer, ArrowLeft } from "lucide-react";
import QRCode from "qrcode";
import { INITIAL_ASSETS } from "../../lib/dev-fixtures";
import { InternalAsset } from "../../lib/types";
import { Button } from "../../components/ui/Button";

interface QrCardProps {
  asset: InternalAsset;
}

const QrCard: React.FC<QrCardProps> = ({ asset }) => {
  const [dataUrl, setDataUrl] = useState<string>("");

  useEffect(() => {
    // Generate QR encoding solely the opaque token URI per threat model
    // e.g. "gtq://asset/gtq_v1_8f9e0a2b"
    QRCode.toDataURL(`gtq://asset/${asset.opaqueToken}`, {
      width: 160,
      margin: 1,
      color: {
        dark: "#000000",
        light: "#ffffff",
      },
      errorCorrectionLevel: "M",
    }).then(setDataUrl);
  }, [asset.opaqueToken]);

  return (
    <div className="border-2 border-slate-900 rounded-xl p-4 bg-white flex items-center justify-between gap-4 max-w-sm shadow-xs break-inside-avoid print:border-black print:shadow-none">
      <div className="space-y-1 text-left flex-1">
        <div className="text-2xs font-extrabold tracking-widest text-slate-800 uppercase">
          Goldtech IT Asset
        </div>
        <div className="font-mono text-base font-black text-black">
          {asset.serviceTag}
        </div>
        <div className="text-xs font-semibold text-slate-900 truncate max-w-[170px]">
          {asset.makeModel}
        </div>
        <div className="text-2xs text-slate-600 font-mono truncate">
          SN: {asset.serialNumber}
        </div>
        <div className="text-3xs text-slate-400 font-mono mt-1">
          {asset.assignedDepartment}
        </div>
      </div>

      <div className="shrink-0 flex flex-col items-center">
        {dataUrl ? (
          <img
            src={dataUrl}
            alt={`QR Code for Service Tag ${asset.serviceTag}`}
            className="w-24 h-24 object-contain"
          />
        ) : (
          <div className="w-24 h-24 bg-slate-100 flex items-center justify-center text-3xs text-slate-400">
            Generating...
          </div>
        )}
        <span className="text-3xs font-mono text-slate-500 mt-0.5">SCAN VIA FIELD APP</span>
      </div>
    </div>
  );
};

export const QrLabelPrint: React.FC = () => {
  const [searchParams] = useSearchParams();
  const tagParam = searchParams.get("tag");

  const [selectedTag, setSelectedTag] = useState<string>(tagParam || "all");

  const assetsToPrint =
    selectedTag === "all"
      ? INITIAL_ASSETS
      : INITIAL_ASSETS.filter((a) => a.serviceTag === selectedTag);

  const handlePrint = () => {
    window.print();
  };

  return (
    <div className="space-y-6">
      {/* Screen-only Controls Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4 print:hidden">
        <div className="flex items-center gap-4">
          <Link to="/assets" className="text-slate-400 hover:text-slate-700">
            <ArrowLeft className="h-5 w-5" />
          </Link>
          <div>
            <h1 className="text-2xl font-bold text-slate-900">Equipment QR Label Generator</h1>
            <p className="text-sm text-slate-500 mt-0.5">
              High-contrast scannable adhesive labels formatted for thermal & laser printers.
            </p>
          </div>
        </div>

        <div className="flex items-center gap-3">
          <select
            value={selectedTag}
            onChange={(e) => setSelectedTag(e.target.value)}
            aria-label="Filter labels by asset tag"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-700 focus:outline-none focus:ring-1 focus:ring-slate-900 cursor-pointer"
          >
            <option value="all">Print All Registered Assets ({INITIAL_ASSETS.length})</option>
            {INITIAL_ASSETS.map((a) => (
              <option key={a.id} value={a.serviceTag}>
                {a.serviceTag} — {a.makeModel}
              </option>
            ))}
          </select>

          <Button variant="primary" onClick={handlePrint} className="gap-2">
            <Printer className="h-4 w-4" />
            <span>Print Labels</span>
          </Button>
        </div>
      </div>

      {/* Printable Labels Canvas */}
      <div className="rounded-2xl border border-slate-200 bg-slate-50/50 p-8 print:p-0 print:border-none print:bg-white">
        <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-6 print:grid-cols-2 print:gap-4">
          {assetsToPrint.map((asset) => (
            <QrCard key={asset.id} asset={asset} />
          ))}
        </div>
      </div>
    </div>
  );
};
