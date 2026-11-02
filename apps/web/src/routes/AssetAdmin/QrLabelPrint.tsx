import React, { useState, useEffect } from "react";
import { Link } from "react-router-dom";
import { Printer, ArrowLeft } from "lucide-react";
import QRCode from "qrcode";
import { Button } from "../../components/ui/Button";

interface SampleAsset {
  serviceTag: string;
  opaqueToken: string;
  makeModel: string;
  serialNumber: string;
  department: string;
}

const SAMPLE_ASSETS: SampleAsset[] = [
  {
    serviceTag: "GT-AST-2026-0001",
    opaqueToken: "gtq_v1_00000000-0000-0000-0000-000000000001",
    makeModel: "Dell Latitude 5440",
    serialNumber: "DL-882910-PH",
    department: "Logistics",
  },
  {
    serviceTag: "GT-AST-2026-0002",
    opaqueToken: "gtq_v1_00000000-0000-0000-0000-000000000002",
    makeModel: "HP ProDesk 400 G9",
    serialNumber: "HP-304912-MNL",
    department: "Accounting",
  },
];

const QrCard: React.FC<{ asset: SampleAsset }> = ({ asset }) => {
  const [dataUrl, setDataUrl] = useState<string>("");

  useEffect(() => {
    // Generates opaque token URI strictly without PII or internal IP
    QRCode.toDataURL(`gtq://asset/${asset.opaqueToken}`, {
      width: 140,
      margin: 1,
      color: { dark: "#000000", light: "#ffffff" },
      errorCorrectionLevel: "M",
    }).then(setDataUrl);
  }, [asset.opaqueToken]);

  return (
    <div className="border border-border-default rounded-lg p-3 bg-surface-pure flex items-center justify-between gap-3 max-w-sm shadow-2xs break-inside-avoid print:border-black print:shadow-none">
      <div className="space-y-0.5 text-left flex-1">
        <div className="text-3xs font-extrabold tracking-widest text-brand-primary uppercase">
          Goldtech IT Asset
        </div>
        <div className="font-mono text-sm font-black text-text-primary">
          {asset.serviceTag}
        </div>
        <div className="text-xs font-semibold text-text-primary truncate max-w-[150px]">
          {asset.makeModel}
        </div>
        <div className="text-3xs text-text-secondary font-mono truncate">
          SN: {asset.serialNumber}
        </div>
        <div className="text-3xs text-text-secondary mt-1">
          {asset.department}
        </div>
      </div>

      <div className="shrink-0 flex flex-col items-center">
        {dataUrl ? (
          <img
            src={dataUrl}
            alt={`QR Code for ${asset.serviceTag}`}
            className="w-20 h-20 object-contain"
          />
        ) : (
          <div className="w-20 h-20 bg-canvas flex items-center justify-center text-3xs text-text-secondary">
            Generating...
          </div>
        )}
        <span className="text-3xs font-mono text-text-secondary mt-0.5">FIELD QR APP</span>
      </div>
    </div>
  );
};

export const QrLabelPrint: React.FC = () => {
  const handlePrint = () => {
    window.print();
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 print:hidden">
        <div className="flex items-center gap-3">
          <Link to="/assets" className="text-text-secondary hover:text-text-primary">
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <div className="flex items-center gap-2">
              <h1 className="text-lg font-bold text-text-primary">Equipment QR Adhesive Labels</h1>
              <span className="text-3xs text-text-secondary bg-surface-secondary px-2 py-0.5 rounded font-mono">
                Verification Preview
              </span>
            </div>
            <p className="text-xs text-text-secondary mt-0.5">
              High-contrast thermal format encoding opaque backend tokens.
            </p>
          </div>
        </div>

        <Button variant="primary" size="sm" onClick={handlePrint} className="gap-1.5 bg-brand-primary">
          <Printer className="h-3.5 w-3.5" />
          <span>Print Thermal Labels</span>
        </Button>
      </div>

      <div className="rounded-xl border border-border-default bg-canvas p-6 print:p-0 print:border-none print:bg-white">
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4 print:grid-cols-2 print:gap-3">
          {SAMPLE_ASSETS.map((asset) => (
            <QrCard key={asset.serviceTag} asset={asset} />
          ))}
        </div>
      </div>
    </div>
  );
};
