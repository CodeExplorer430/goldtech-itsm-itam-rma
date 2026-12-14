import {
  ApiError,
  ApiResponse,
  CSRF_FETCH_TIMEOUT_MS,
  apiClient,
  clearCachedCsrf,
  fetchCsrfToken,
  getAuthSessionEpoch,
  getSessionAbortSignal,
  markApiReachable,
  notifyUnauthorized,
  parseRetryAfterSeconds,
  resolveSafeApiUrl,
} from "./api-client";
import {
  AccountPage,
  AccountResponsibilities,
  AccountSummary,
  ChangePasswordRequest,
  CreateAccountRequest,
  CreateAccountResponse,
  DisableAccountResponse,
  IssuePasswordResetRequest,
  IssuedCodeResponse,
  OrdinaryRole,
  ProblemDetails,
  ReactivateAccountRequest,
  ReauthenticateResponse,
  RedeemCredentialRequest,
  SecurityEventItem,
  SecurityEventPage,
  UpdateAccountRequest,
} from "./types";

export {
  ACCESS_CATEGORIES,
  ACCOUNT_ERROR_LABELS,
  ORDINARY_ROLES,
  PASSWORD_MAX_LENGTH,
  PASSWORD_MIN_LENGTH,
  USERNAME_PATTERN,
  VERIFICATION_CHANNELS,
  classifyPasswordAuthError,
  formatAccountAdminError,
  formatRedeemError,
  formatSecurityEventAction,
  formatSecurityEventActor,
  isReauthenticationRequired,
  isWrongPasswordError,
  validateNewPasswordClient,
  validateUsernameClient,
} from "./account-validation";

export const SECRET_OUTCOME_UNCERTAIN_MESSAGE =
  "The server response could not be confirmed. Do not retry blindly—refresh the account status first and explicitly reissue a new one-time code if needed.";

/**
 * Single-attempt POST helper for secret-issuing endpoints (create, activation, password-reset).
 * Never auto-retries on CSRF failure, timeout, network drop, or 5xx so a one-time code is
 * never silently superseded or duplicated without operator visibility.
 */
async function postSecretIssuingEndpoint<T>(
  endpoint: string,
  options: { body?: unknown; version?: number | string; timeoutMs?: number } = {}
): Promise<ApiResponse<T>> {
  const url = resolveSafeApiUrl(endpoint);
  const timeoutMs = options.timeoutMs ?? 12_000;
  const requestEpoch = getAuthSessionEpoch();

  let csrfToken: string;
  try {
    csrfToken = await fetchCsrfToken({
      timeoutMs: Math.min(timeoutMs, CSRF_FETCH_TIMEOUT_MS),
    });
  } catch (err) {
    if (err instanceof ApiError && err.status === 401) {
      throw err;
    }
    throw new ApiError(400, {
      title: "CSRF Token Required",
      status: 400,
      code: "csrf_token_missing",
      detail: "Failed to retrieve anti-forgery token before administrative action.",
    });
  }

  const headers = new Headers({
    Accept: "application/json",
    "X-CSRF-TOKEN": csrfToken,
  });
  if (options.body !== undefined) {
    headers.set("Content-Type", "application/json");
  }
  if (options.version !== undefined && options.version !== null) {
    const etagHeader =
      typeof options.version === "string"
        ? options.version.startsWith('"')
          ? options.version
          : `"${options.version}"`
        : `"${options.version}"`;
    headers.set("If-Match", etagHeader);
  }

  const timeoutController = new AbortController();
  const timeoutId = setTimeout(() => timeoutController.abort(), timeoutMs);
  const sessionSignal = getSessionAbortSignal();
  const onSessionAbort = () => timeoutController.abort(sessionSignal.reason);
  if (sessionSignal.aborted) {
    timeoutController.abort(sessionSignal.reason);
  } else {
    sessionSignal.addEventListener("abort", onSessionAbort, { once: true });
  }

  try {
    let response: Response;
    try {
      response = await fetch(url, {
        method: "POST",
        headers,
        body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
        credentials: "include",
        signal: timeoutController.signal,
      });
    } catch {
      throw new ApiError(503, {
        title: "Outcome Uncertain",
        status: 503,
        code: "secret_outcome_uncertain",
        detail: SECRET_OUTCOME_UNCERTAIN_MESSAGE,
      });
    }

    if (response.status < 500) {
      markApiReachable();
    }

    if (response.status === 401 && requestEpoch === getAuthSessionEpoch()) {
      clearCachedCsrf();
      notifyUnauthorized();
    }

    if (!response.ok) {
      let problem: ProblemDetails;
      try {
        const parsed = (await response.json()) as Partial<ProblemDetails>;
        problem = {
          type: parsed.type,
          title: parsed.title || response.statusText || "Server Error",
          status: typeof parsed.status === "number" ? parsed.status : response.status,
          detail: parsed.detail,
          instance: parsed.instance,
          code: parsed.code,
          correlationId: parsed.correlationId,
        };
      } catch {
        problem = {
          title: response.statusText || "Server Error",
          status: response.status,
          detail:
            response.status >= 500
              ? SECRET_OUTCOME_UNCERTAIN_MESSAGE
              : `API request failed with HTTP ${response.status}`,
        };
      }
      if (response.status >= 500 && !problem.detail) {
        problem.detail = SECRET_OUTCOME_UNCERTAIN_MESSAGE;
      }
      const retryAfter = parseRetryAfterSeconds(
        response.headers?.get?.("Retry-After") ?? null
      );
      throw new ApiError(response.status, problem, retryAfter);
    }

    const etag = response.headers.get("ETag");
    let version: number | null = null;
    if (etag) {
      const parsed = Number.parseInt(etag.replace(/"/g, ""), 10);
      if (!Number.isNaN(parsed)) version = parsed;
    }

    const data = (await response.json()) as T;
    return { data, etag, version };
  } finally {
    clearTimeout(timeoutId);
    sessionSignal.removeEventListener("abort", onSessionAbort);
  }
}

// Public Recovery & Activation (Unauthenticated)
export async function redeemPasswordReset(input: RedeemCredentialRequest): Promise<void> {
  await apiClient<void>("/api/v1/auth/reset-password", {
    method: "POST",
    body: JSON.stringify(input),
    skipCsrf: true,
    skipUnauthorizedCallback: true,
  });
}

export async function redeemAccountActivation(input: RedeemCredentialRequest): Promise<void> {
  await apiClient<void>("/api/v1/auth/activate", {
    method: "POST",
    body: JSON.stringify(input),
    skipCsrf: true,
    skipUnauthorizedCallback: true,
  });
}

// Authenticated Self-Service Security
export async function changeOwnPassword(input: ChangePasswordRequest): Promise<void> {
  await apiClient<void>("/api/v1/auth/change-password", {
    method: "POST",
    body: JSON.stringify(input),
    skipUnauthorizedCallback: true,
  });
}

export async function reauthenticateSession(
  currentPassword: string
): Promise<ReauthenticateResponse> {
  const res = await apiClient<ReauthenticateResponse>("/api/v1/auth/reauthenticate", {
    method: "POST",
    body: JSON.stringify({ currentPassword }),
    skipUnauthorizedCallback: true,
  });
  return res.data;
}

export async function getOwnSecurityEvents(): Promise<SecurityEventItem[]> {
  const res = await apiClient<SecurityEventPage>("/api/v1/auth/security-events");
  return Array.isArray(res.data?.items) ? res.data.items : [];
}

// Account Administration (AccountAdmin role)
export interface ListAccountsParams {
  q?: string;
  status?: string;
  role?: string;
  accessCategory?: string;
  limit?: number;
  cursor?: string | null;
}

export async function listAccounts(params: ListAccountsParams = {}): Promise<AccountPage> {
  const search = new URLSearchParams();
  if (params.q?.trim()) search.set("q", params.q.trim());
  if (params.status?.trim()) search.set("status", params.status.trim());
  if (params.role?.trim()) search.set("role", params.role.trim());
  if (params.accessCategory?.trim()) search.set("accessCategory", params.accessCategory.trim());
  if (params.limit !== undefined) search.set("limit", String(params.limit));
  if (params.cursor) search.set("cursor", params.cursor);

  const qs = search.toString();
  const res = await apiClient<AccountPage>(qs ? `/api/v1/accounts?${qs}` : "/api/v1/accounts");
  return {
    items: Array.isArray(res.data?.items) ? res.data.items : [],
    nextCursor: res.data?.nextCursor ?? null,
  };
}

export async function getAccount(id: string): Promise<{
  account: AccountSummary;
  etag: string | null;
  version: number;
}> {
  const res = await apiClient<AccountSummary>(`/api/v1/accounts/${encodeURIComponent(id.trim())}`);
  return {
    account: res.data,
    etag: res.etag ?? `"${res.data.accountVersion}"`,
    version: res.version ?? res.data.accountVersion,
  };
}

export async function getAccountResponsibilities(id: string): Promise<AccountResponsibilities> {
  const res = await apiClient<AccountResponsibilities>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/responsibilities`
  );
  return res.data;
}

export async function getAccountSecurityEvents(id: string): Promise<SecurityEventItem[]> {
  const res = await apiClient<SecurityEventPage>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/security-events`
  );
  return Array.isArray(res.data?.items) ? res.data.items : [];
}

export async function createAccount(
  input: CreateAccountRequest
): Promise<ApiResponse<CreateAccountResponse>> {
  return postSecretIssuingEndpoint<CreateAccountResponse>("/api/v1/accounts", { body: input });
}

export async function updateAccount(
  id: string,
  version: number,
  input: UpdateAccountRequest
): Promise<ApiResponse<AccountSummary>> {
  return apiClient<AccountSummary>(`/api/v1/accounts/${encodeURIComponent(id.trim())}`, {
    method: "PATCH",
    version,
    body: JSON.stringify(input),
  });
}

export async function updateAccountRoles(
  id: string,
  version: number,
  roles: OrdinaryRole[]
): Promise<ApiResponse<AccountSummary>> {
  return apiClient<AccountSummary>(`/api/v1/accounts/${encodeURIComponent(id.trim())}/roles`, {
    method: "PUT",
    version,
    body: JSON.stringify({ roles }),
  });
}

export async function reissueActivationCode(
  id: string,
  version: number
): Promise<ApiResponse<IssuedCodeResponse>> {
  return postSecretIssuingEndpoint<IssuedCodeResponse>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/activation`,
    { version }
  );
}

export async function issuePasswordResetCode(
  id: string,
  version: number | string,
  payload: IssuePasswordResetRequest
): Promise<ApiResponse<IssuedCodeResponse>> {
  const trimmedReason = payload.reason?.trim();
  const body: IssuePasswordResetRequest = {
    verificationConfirmed: payload.verificationConfirmed,
    ...(payload.verificationChannel ? { verificationChannel: payload.verificationChannel } : {}),
    ...(trimmedReason ? { reason: trimmedReason } : {}),
  };
  return postSecretIssuingEndpoint<IssuedCodeResponse>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/password-reset`,
    { version, body }
  );
}

export async function unlockAccount(
  id: string,
  version: number
): Promise<ApiResponse<AccountSummary>> {
  return apiClient<AccountSummary>(`/api/v1/accounts/${encodeURIComponent(id.trim())}/unlock`, {
    method: "POST",
    version,
  });
}

export async function disableAccount(
  id: string,
  version: number,
  reason?: string | null
): Promise<ApiResponse<DisableAccountResponse>> {
  return apiClient<DisableAccountResponse>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/disable`,
    {
      method: "POST",
      version,
      body: JSON.stringify({ reason: reason?.trim() || null }),
    }
  );
}

export async function reactivateAccount(
  id: string,
  version: number,
  input: ReactivateAccountRequest = {}
): Promise<ApiResponse<AccountSummary>> {
  return apiClient<AccountSummary>(
    `/api/v1/accounts/${encodeURIComponent(id.trim())}/reactivate`,
    {
      method: "POST",
      version,
      body: JSON.stringify(input),
    }
  );
}

export async function revokeAccountSessions(
  id: string,
  version: number
): Promise<ApiResponse<void>> {
  return apiClient<void>(`/api/v1/accounts/${encodeURIComponent(id.trim())}/revoke-sessions`, {
    method: "POST",
    version,
  });
}
