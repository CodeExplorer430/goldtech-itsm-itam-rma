import React, { useRef, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import {
  ArrowLeft,
  HardDrive,
  MapPin,
  ShieldAlert,
  Send,
  AlertCircle,
} from "lucide-react";
import { AssetView, RegisterAsset } from "../../lib/types";
import {
  apiClient,
  ApiError,
  buildCommandFingerprint,
  formatApiError,
  PendingCommandKeyState,
  resolvePendingCommandKey,
  shouldRotateCommandKey,
} from "../../lib/api-client";
import { useAuth } from "../../lib/auth-context";
import { Button } from "../../components/ui/Button";

export const AssetCreate: React.FC = () => {
  const navigate = useNavigate();
  const { isAssetAdmin } = useAuth();

  const [description, setDescription] = useState("");
  const [specifications, setSpecifications] = useState("");
  const [condition, setCondition] = useState("Good");
  const [location, setLocation] = useState("");

  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const pendingKeyRef = useRef<PendingCommandKeyState | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage(null);

    const trimmedDesc = description.trim();
    const trimmedCond = condition.trim();
    const trimmedLoc = location.trim();
    const trimmedSpecs = specifications.trim();

    if (!trimmedDesc || !trimmedCond || !trimmedLoc) {
      setErrorMessage("Description, condition, and location are required.");
      return;
    }

    if (trimmedDesc.length > 200) {
      setErrorMessage("Description must be 200 characters or fewer.");
      return;
    }

    if (trimmedCond.length > 100) {
      setErrorMessage("Condition must be 100 characters or fewer.");
      return;
    }

    if (trimmedLoc.length > 200) {
      setErrorMessage("Location must be 200 characters or fewer.");
      return;
    }

    if (trimmedSpecs.length > 10000) {
      setErrorMessage("Specifications must be 10000 characters or fewer.");
      return;
    }

    const payload: RegisterAsset = {
      description: trimmedDesc,
      specifications: trimmedSpecs,
      condition: trimmedCond,
      location: trimmedLoc,
    };

    const fingerprint = buildCommandFingerprint("/api/v1/assets", null, payload);
    const keyState = resolvePendingCommandKey(pendingKeyRef.current, fingerprint);
    pendingKeyRef.current = keyState;

    setIsSubmitting(true);
    try {
      const res = await apiClient<AssetView>("/api/v1/assets", {
        method: "POST",
        body: JSON.stringify(payload),
        idempotencyKey: keyState.key,
      });

      pendingKeyRef.current = null;
      navigate(`/assets/${res.data.id}`);
    } catch (err) {
      if (shouldRotateCommandKey(err)) {
        pendingKeyRef.current = null;
      }

      if (err instanceof ApiError) {
        if (err.status === 404) {
          setErrorMessage(
            "Asset registration endpoint (POST /api/v1/assets) is not enabled on this backend instance (HTTP 404)."
          );
        } else if (err.status === 403) {
          setErrorMessage(
            formatApiError(
              err,
              "Permission denied (HTTP 403): AssetAdmin role is required to register internal IT assets."
            )
          );
        } else if (err.status === 401) {
          setErrorMessage("Authentication required (HTTP 401). Please sign in again.");
        } else {
          setErrorMessage(formatApiError(err, "Asset registration failed."));
        }
      } else {
        setErrorMessage(
          "Unable to reach POST /api/v1/assets. No synthetic record was created locally."
        );
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="max-w-3xl mx-auto space-y-4">
      {/* Header */}
      <div className="flex items-center gap-3">
        <Link to="/assets" aria-label="Back to Asset Catalog" className="text-text-secondary hover:text-text-primary">
          <ArrowLeft className="h-4 w-4" />
        </Link>
        <div>
          <h1 className="text-lg font-bold text-text-primary">Register Internal IT Asset</h1>
          <p className="text-xs text-text-secondary">
            Registers company-owned equipment in the authoritative ITAM registry. Service tag and QR token are server-assigned.
          </p>
        </div>
      </div>

      {!isAssetAdmin && (
        <div
          role="status"
          className="flex items-start gap-2.5 rounded-lg border border-status-warning/30 bg-status-warning/10 p-3.5 text-xs text-status-warning"
        >
          <ShieldAlert className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="leading-relaxed">
            <strong className="font-semibold">AssetAdmin Role Required:</strong> Your current session does not hold the{" "}
            <span className="font-mono">AssetAdmin</span> role. Submitting this form will be rejected by server policy (HTTP 403).
          </div>
        </div>
      )}

      {errorMessage && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-lg border border-status-danger/30 bg-status-danger/10 p-3.5 text-xs text-status-danger"
        >
          <AlertCircle className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="leading-relaxed">{errorMessage}</div>
        </div>
      )}

      {/* Registration Form */}
      <form
        onSubmit={handleSubmit}
        className="space-y-4 rounded-xl border border-border-default bg-surface-pure p-6 shadow-2xs"
      >
        <div className="rounded-lg border border-brand-primary/20 bg-surface-secondary p-3.5 text-xs text-text-secondary space-y-1">
          <div className="flex items-center gap-1.5 font-semibold text-text-primary">
            <ShieldAlert className="h-3.5 w-3.5 text-brand-primary" />
            <span>Authoritative Asset Identifiers</span>
          </div>
          <p className="text-3xs leading-relaxed">
            Service tags and 64-character hexadecimal QR tokens are allocated exclusively by the backend database upon transaction commit.
          </p>
        </div>

        {/* Description & Condition */}
        <div className="space-y-3">
          <h2 className="text-xs font-bold uppercase tracking-wider text-text-secondary flex items-center gap-1.5 border-b border-border-default pb-1.5">
            <HardDrive className="h-3.5 w-3.5" />
            <span>Asset Profile</span>
          </h2>

          <div>
            <div className="flex justify-between items-center mb-1">
              <label
                htmlFor="asset-description-input"
                className="block text-3xs font-semibold text-text-primary"
              >
                Asset Description <span className="text-status-danger">*</span>
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {description.length}/200
              </span>
            </div>
            <input
              id="asset-description-input"
              type="text"
              required
              maxLength={200}
              placeholder="e.g. Dell Latitude 5440 Laptop (Logistics)"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            <div>
              <div className="flex justify-between items-center mb-1">
                <label
                  htmlFor="asset-condition-input"
                  className="block text-3xs font-semibold text-text-primary"
                >
                  Initial Condition <span className="text-status-danger">*</span>
                </label>
                <span className="text-3xs text-text-secondary font-mono tabular-nums">
                  {condition.length}/100
                </span>
              </div>
              <input
                id="asset-condition-input"
                type="text"
                required
                maxLength={100}
                placeholder="e.g. Good, New, Refurbished"
                value={condition}
                onChange={(e) => setCondition(e.target.value)}
                className="w-full rounded-md border border-border-default bg-white px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
              />
            </div>

            <div>
              <div className="flex justify-between items-center mb-1">
                <label
                  htmlFor="asset-location-input"
                  className="block text-3xs font-semibold text-text-primary"
                >
                  Physical Location <span className="text-status-danger">*</span>
                </label>
                <span className="text-3xs text-text-secondary font-mono tabular-nums">
                  {location.length}/200
                </span>
              </div>
              <div className="relative">
                <MapPin className="absolute left-2.5 top-2 h-3.5 w-3.5 text-text-secondary" />
                <input
                  id="asset-location-input"
                  type="text"
                  required
                  maxLength={200}
                  placeholder="e.g. Main HQ - Warehouse Office B"
                  value={location}
                  onChange={(e) => setLocation(e.target.value)}
                  className="w-full rounded-md border border-border-default bg-white pl-8 pr-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
                />
              </div>
            </div>
          </div>

          <div>
            <div className="flex justify-between items-center mb-1">
              <label
                htmlFor="asset-specifications-input"
                className="block text-3xs font-semibold text-text-primary"
              >
                Technical Specifications
              </label>
              <span className="text-3xs text-text-secondary font-mono tabular-nums">
                {specifications.length}/10000
              </span>
            </div>
            <textarea
              id="asset-specifications-input"
              rows={4}
              maxLength={10000}
              placeholder="e.g. CPU: Intel Core i5-1335U, RAM: 16GB DDR5, Storage: 512GB NVMe SSD, Serial: DL-882910-PH"
              value={specifications}
              onChange={(e) => setSpecifications(e.target.value)}
              className="w-full rounded-md border border-border-default bg-white p-3 text-xs text-text-primary leading-relaxed focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        {/* Action Buttons */}
        <div className="flex items-center justify-end gap-2 pt-3 border-t border-border-default">
          <Link to="/assets">
            <Button type="button" variant="outline" size="sm">
              Cancel
            </Button>
          </Link>
          <Button
            type="submit"
            variant="primary"
            size="sm"
            isLoading={isSubmitting}
            className="gap-1.5 bg-brand-primary"
          >
            <Send className="h-3.5 w-3.5" />
            <span>Register &amp; Allocate Service Tag</span>
          </Button>
        </div>
      </form>
    </div>
  );
};
