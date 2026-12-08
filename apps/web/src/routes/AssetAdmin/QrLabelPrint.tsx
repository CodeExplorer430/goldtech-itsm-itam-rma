import React, { useState, useEffect, useCallback } from "react";
import { Link } from "react-router-dom";
import { Printer, ArrowLeft, QrCode, ShieldAlert, RefreshCw } from "lucide-react";
import QRCode from "qrcode";
import { AssetPage, AssetView } from "../../lib/types";
import { apiClient, ApiError, formatApiError, isValidQrToken } from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Button } from "../../components/ui/Button";

const QrCard: React.FC<{ asset: AssetView; qrToken: string }> = ({ asset, qrToken }) => {
  const [dataUrl, setDataUrl] = useState<string>("");

  useEffect(() => {
    QRCode.toDataURL(`gtq://asset/${qrToken}`, {
      width: 140,
      margin: 1,
      color: { dark: "#000000", light: "#ffffff" },
      errorCorrectionLevel: "M",
    })
      .then(setDataUrl)
      .catch(() => setDataUrl(""));
  }, [qrToken]);

  return (
    <div className="border border-border-default rounded-lg p-3 bg-surface-pure flex items-center justify-between gap-3 max-w-sm shadow-2xs break-inside-avoid print:border-black print:shadow-none">
      <div className="space-y-0.5 text-left flex-1 min-w-0">
        <div className="text-3xs font-extrabold tracking-widest text-brand-primary uppercase">
          Goldtech IT Asset
        </div>
        <div className="font-mono text-sm font-black text-text-primary tabular-nums">
          {asset.serviceTag}
        </div>
        <div className="text-xs font-semibold text-text-primary truncate">
          {asset.description}
        </div>
        <div className="text-3xs text-text-secondary truncate">{asset.location}</div>
        <div className="text-3xs text-text-secondary font-mono truncate">
          {qrToken.slice(0, 16)}...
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
            Rendering...
          </div>
        )}
        <span className="text-3xs font-mono text-text-secondary mt-0.5">FIELD QR</span>
      </div>
    </div>
  );
};

export const QrLabelPrint: React.FC = () => {
  const { isAssetAdmin } = useAuth();
  const [assets, setAssets] = useState<AssetView[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const loadAssets = useCallback(async (afterCursor?: string) => {
    setIsLoading(true);
    setErrorMessage(null);
    try {
      const params = new URLSearchParams({ limit: "25" });
      if (afterCursor) {
        params.set("after", afterCursor);
      }
      const res = await apiClient<AssetPage>(`/api/v1/assets?${params.toString()}`);
      const items = res.data.items || [];
      setAssets((prev) => (afterCursor ? [...prev, ...items] : items));
      setNextCursor(res.data.nextCursor ?? null);
    } catch (err) {
      if (!afterCursor) {
        setAssets([]);
        setNextCursor(null);
      }
      if (err instanceof ApiError && err.status === 404) {
        setErrorMessage(
          "Asset registry endpoint (GET /api/v1/assets) is not enabled on this backend instance (HTTP 404)."
        );
      } else {
        setErrorMessage(formatApiError(err, "Failed to load assets for QR label printing."));
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    loadAssets();
  }, [loadAssets]);

  const printableAssets = isAssetAdmin
    ? assets.filter((a): a is AssetView & { qrToken: string } => isValidQrToken(a.qrToken))
    : [];

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 print:hidden">
        <div className="flex items-center gap-3">
          <Link to="/assets" aria-label="Back to Asset Catalog" className="text-text-secondary hover:text-text-primary">
            <ArrowLeft className="h-4 w-4" />
          </Link>
          <div>
            <h1 className="text-lg font-bold text-text-primary">Equipment QR Adhesive Labels</h1>
            <p className="text-xs text-text-secondary mt-0.5">
              Thermal label sheet rendered strictly from live server-issued service tags and 64-hex QR tokens.
            </p>
          </div>
        </div>

        <div className="flex items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => loadAssets()}
            disabled={isLoading}
            className="gap-1.5"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${isLoading ? "animate-spin" : ""}`} />
            <span>Sync</span>
          </Button>
          <Button
            variant="primary"
            size="sm"
            onClick={() => window.print()}
            disabled={printableAssets.length === 0}
            className="gap-1.5 bg-brand-primary"
          >
            <Printer className="h-3.5 w-3.5" />
            <span>Print Thermal Labels</span>
          </Button>
        </div>
      </div>

      {!isAssetAdmin && (
        <div
          role="status"
          className="flex items-start gap-2.5 rounded-lg border border-status-warning/30 bg-status-warning/10 p-3.5 text-xs text-status-warning print:hidden"
        >
          <ShieldAlert className="h-4 w-4 shrink-0 mt-0.5" />
          <div>
            <strong className="font-semibold">AssetAdmin Role Required:</strong> Server-issued 64-hex{" "}
            <span className="font-mono">qrToken</span> values are returned only to{" "}
            <span className="font-mono">AssetAdmin</span> users. No synthetic QR codes are generated.
          </div>
        </div>
      )}

      {errorMessage && (
        <div
          role="alert"
          className="rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger print:hidden"
        >
          {errorMessage}
        </div>
      )}

      <div className="rounded-xl border border-border-default bg-canvas p-6 print:p-0 print:border-none print:bg-white">
        {isLoading && assets.length === 0 ? (
          <div className="py-12 text-center">
            <div className="h-6 w-6 animate-spin rounded-full border-2 border-brand-primary border-t-transparent mx-auto" />
            <p className="mt-2 text-xs text-text-secondary">Loading live asset tokens...</p>
          </div>
        ) : printableAssets.length === 0 ? (
          <div className="py-12 text-center space-y-2">
            <QrCode className="h-8 w-8 text-text-secondary/50 mx-auto" />
            <p className="text-sm font-semibold text-text-primary">No Printable QR Labels Available</p>
            <p className="text-xs text-text-secondary max-w-md mx-auto">
              {!isAssetAdmin
                ? "Sign in with an AssetAdmin account to retrieve server-issued QR tokens."
                : assets.length === 0
                  ? "No registered assets were returned by GET /api/v1/assets."
                  : "Loaded assets do not contain a valid 64-character hexadecimal qrToken."}
            </p>
          </div>
        ) : (
          <>
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4 print:grid-cols-2 print:gap-3">
              {printableAssets.map((asset) => (
                <QrCard key={asset.id} asset={asset} qrToken={asset.qrToken} />
              ))}
            </div>

            {nextCursor && (
              <div className="mt-4 text-center print:hidden">
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => loadAssets(nextCursor)}
                  isLoading={isLoading}
                >
                  Load More Assets
                </Button>
              </div>
            )}
          </>
        )}
      </div>
    </div>
  );
};
