import React, { useState } from "react";
import { UserPlus } from "lucide-react";
import { Modal } from "../ui/Modal";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import {
  ACCESS_CATEGORIES,
  ORDINARY_ROLES,
  createAccount,
  isReauthenticationRequired,
  validateUsernameClient,
} from "../../lib/accounts-api";
import { formatApiError } from "../../lib/api-client";
import {
  AccessCategory,
  CreateAccountResponse,
  OrdinaryRole,
} from "../../lib/types";

interface CreateAccountModalProps {
  isOpen: boolean;
  onClose: () => void;
  onCreated: (response: CreateAccountResponse) => void;
  onRequireReauth: (retryAction: () => Promise<void>) => void;
}

export const CreateAccountModal: React.FC<CreateAccountModalProps> = ({
  isOpen,
  onClose,
  onCreated,
  onRequireReauth,
}) => {
  const [username, setUsername] = useState("");
  const [displayName, setDisplayName] = useState("");
  const [department, setDepartment] = useState("");
  const [supportedOrganization, setSupportedOrganization] = useState("");
  const [site, setSite] = useState("");
  const [accessCategory, setAccessCategory] = useState<AccessCategory>("Employee");
  const [accessExpiresLocal, setAccessExpiresLocal] = useState("");
  const [roles, setRoles] = useState<OrdinaryRole[]>(["Requester"]);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const resetForm = () => {
    setUsername("");
    setDisplayName("");
    setDepartment("");
    setSupportedOrganization("");
    setSite("");
    setAccessCategory("Employee");
    setAccessExpiresLocal("");
    setRoles(["Requester"]);
    setErrorMsg(null);
  };

  const handleClose = () => {
    resetForm();
    onClose();
  };

  const toggleRole = (role: OrdinaryRole) => {
    setRoles((prev) =>
      prev.includes(role) ? prev.filter((r) => r !== role) : [...prev, role]
    );
  };

  const submitCreate = async () => {
    setErrorMsg(null);
    const usernameError = validateUsernameClient(username);
    if (usernameError) {
      setErrorMsg(usernameError);
      return;
    }
    if (roles.length === 0) {
      setErrorMsg("Select at least one ordinary role for the new account.");
      return;
    }

    let accessExpiresAt: string | null = null;
    if (accessExpiresLocal.trim()) {
      const parsed = new Date(accessExpiresLocal);
      if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= Date.now()) {
        setErrorMsg("Access expiry must be a valid future date and time.");
        return;
      }
      accessExpiresAt = parsed.toISOString();
    }

    setIsSubmitting(true);
    try {
      const res = await createAccount({
        username: username.trim(),
        displayName: displayName.trim() || null,
        department: department.trim() || null,
        supportedOrganization: supportedOrganization.trim() || null,
        site: site.trim() || null,
        accessCategory,
        accessExpiresAt,
        roles,
      });
      resetForm();
      onCreated(res.data);
    } catch (err) {
      if (isReauthenticationRequired(err)) {
        onRequireReauth(submitCreate);
        return;
      }
      setErrorMsg(formatApiError(err, "Could not create account."));
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    void submitCreate();
  };

  return (
    <Modal
      isOpen={isOpen}
      onClose={handleClose}
      title="Create Account"
      description="Provision a new pending-activation account and generate a single-use 24-hour activation code."
      maxWidth="xl"
    >
      <form onSubmit={handleSubmit} className="space-y-4">
        {errorMsg && <Alert type="error">{errorMsg}</Alert>}

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
          <div>
            <label htmlFor="create-username" className="block text-xs font-semibold text-text-primary mb-1">
              Username <span className="text-status-danger">*</span>
            </label>
            <input
              id="create-username"
              type="text"
              required
              maxLength={120}
              placeholder="e.g. jane.santos"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <label htmlFor="create-display-name" className="block text-xs font-semibold text-text-primary mb-1">
              Display Name
            </label>
            <input
              id="create-display-name"
              type="text"
              maxLength={120}
              placeholder="e.g. Jane Santos"
              value={displayName}
              onChange={(e) => setDisplayName(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <label htmlFor="create-department" className="block text-xs font-semibold text-text-primary mb-1">
              Department
            </label>
            <input
              id="create-department"
              type="text"
              maxLength={120}
              placeholder="e.g. IT Support"
              value={department}
              onChange={(e) => setDepartment(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <label htmlFor="create-supported-org" className="block text-xs font-semibold text-text-primary mb-1">
              Supported Organization
            </label>
            <input
              id="create-supported-org"
              type="text"
              maxLength={120}
              placeholder="e.g. Goldtech International"
              value={supportedOrganization}
              onChange={(e) => setSupportedOrganization(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <label htmlFor="create-site" className="block text-xs font-semibold text-text-primary mb-1">
              Site
            </label>
            <input
              id="create-site"
              type="text"
              maxLength={120}
              placeholder="e.g. Headquarters"
              value={site}
              onChange={(e) => setSite(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>

          <div>
            <label htmlFor="create-access-category" className="block text-xs font-semibold text-text-primary mb-1">
              Access Category
            </label>
            <select
              id="create-access-category"
              value={accessCategory}
              onChange={(e) => setAccessCategory(e.target.value as AccessCategory)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            >
              {ACCESS_CATEGORIES.map((cat) => (
                <option key={cat} value={cat}>
                  {cat}
                </option>
              ))}
            </select>
          </div>

          <div className="sm:col-span-2">
            <label htmlFor="create-access-expires" className="block text-xs font-semibold text-text-primary mb-1">
              Access Expiry (Optional — recommended for interns &amp; contractors)
            </label>
            <input
              id="create-access-expires"
              type="datetime-local"
              value={accessExpiresLocal}
              onChange={(e) => setAccessExpiresLocal(e.target.value)}
              disabled={isSubmitting}
              className="w-full rounded-md border border-border-default bg-canvas px-3 py-1.5 text-xs text-text-primary focus:border-brand-primary focus:outline-none focus:ring-2 focus:ring-focus-ring"
            />
          </div>
        </div>

        <fieldset className="rounded-lg border border-border-default bg-canvas p-3.5 space-y-2">
          <legend className="text-xs font-semibold text-text-primary px-1">
            Ordinary Roles <span className="text-status-danger">*</span>
          </legend>
          <div className="grid grid-cols-2 sm:grid-cols-3 gap-2">
            {ORDINARY_ROLES.map((role) => {
              const checked = roles.includes(role);
              return (
                <label
                  key={role}
                  className="flex items-center gap-2 rounded-md border border-border-default bg-surface-pure px-2.5 py-2 text-xs text-text-primary cursor-pointer hover:bg-surface-secondary/50"
                >
                  <input
                    type="checkbox"
                    checked={checked}
                    onChange={() => toggleRole(role)}
                    disabled={isSubmitting}
                    className="h-3.5 w-3.5 rounded border-border-default text-brand-primary focus:ring-2 focus:ring-focus-ring"
                  />
                  <span>{role}</span>
                </label>
              );
            })}
          </div>
          <p className="text-3xs text-text-secondary">
            Only ordinary workplace roles can be assigned here. Elevated AccountAdmin privileges are
            managed exclusively through the operator channel.
          </p>
        </fieldset>

        <div className="flex justify-end gap-2 pt-2">
          <Button type="button" variant="outline" onClick={handleClose} disabled={isSubmitting}>
            Cancel
          </Button>
          <Button
            type="submit"
            variant="primary"
            isLoading={isSubmitting}
            className="gap-1.5"
          >
            <UserPlus className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Create Account &amp; Issue Code</span>
          </Button>
        </div>
      </form>
    </Modal>
  );
};
