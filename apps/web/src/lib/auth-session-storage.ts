import {
  ApiError,
  advanceAuthSessionEpoch,
  apiClient,
  clearCachedCsrf,
  fetchCsrfToken,
  getAuthSessionEpoch,
} from "./api-client";
import { UserSession } from "./types";

export const LOGOUT_PENDING_STORAGE_KEY = "goldtech-web-logout-pending";
export const LOGOUT_EVENT_STORAGE_KEY = "goldtech-web-logout-event";
export const AUTH_BROADCAST_CHANNEL_NAME = "goldtech-web-auth";
export const LOGOUT_REQUEST_TIMEOUT_MS = 8_000;

export type LogoutEndpoint = "/api/v1/auth/logout" | "/api/v1/auth/logout-all";

export const LOGOUT_UNCONFIRMED_WARNING =
  "Signed out on this browser, but the server could not confirm that your session cookie was revoked. Retry sign-out once connected, or sign in again to replace the session.";

export const LOGOUT_PENDING_RESTORE_WARNING =
  "A previous sign-out on this browser could not be confirmed by the server. Retry sign-out to clear the server session, or sign in again to replace it.";

export interface StorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

export interface BroadcastChannelLike {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (event: { data: unknown }) => void): void;
  removeEventListener(type: "message", listener: (event: { data: unknown }) => void): void;
  close(): void;
}

export interface CrossTabAuthEnvironment {
  storage?: StorageLike | null;
  addStorageListener?: (listener: (event: { key: string | null; newValue: string | null }) => void) => () => void;
  createChannel?: (name: string) => BroadcastChannelLike | null;
}

export interface MeResponse {
  id: string;
  roles: string[];
  username?: string;
  displayName?: string | null;
  department?: string | null;
  supportedOrganization?: string | null;
  site?: string | null;
  accessCategory?: string;
  accessExpiresAt?: string | null;
  reauthenticatedAt?: string | null;
}

export function mapMeToUserSession(
  me: MeResponse,
  fallbackUsername?: string
): UserSession {
  const resolvedUsername = me.username?.trim() || fallbackUsername;
  const session: UserSession = {
    id: me.id,
    roles: me.roles,
    username: resolvedUsername,
  };
  if (me.displayName !== undefined) session.displayName = me.displayName;
  if (me.department !== undefined) session.department = me.department;
  if (me.supportedOrganization !== undefined) {
    session.supportedOrganization = me.supportedOrganization;
  }
  if (me.site !== undefined) session.site = me.site;
  if (me.accessCategory !== undefined) session.accessCategory = me.accessCategory;
  if (me.accessExpiresAt !== undefined) session.accessExpiresAt = me.accessExpiresAt;
  if (me.reauthenticatedAt !== undefined) session.reauthenticatedAt = me.reauthenticatedAt;
  return session;
}

export interface LogoutExecutionResult {
  revoked: boolean;
  superseded: boolean;
  warning: string | null;
}

function getDefaultStorage(): StorageLike | null {
  if (typeof window === "undefined") return null;
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}

function createDefaultChannel(name: string): BroadcastChannelLike | null {
  if (typeof BroadcastChannel === "undefined") return null;
  try {
    return new BroadcastChannel(name) as unknown as BroadcastChannelLike;
  } catch {
    return null;
  }
}

function addDefaultStorageListener(
  listener: (event: { key: string | null; newValue: string | null }) => void
): () => void {
  if (typeof window === "undefined" || typeof window.addEventListener !== "function") {
    return () => {};
  }
  const wrapped = (event: StorageEvent) => {
    listener({ key: event.key, newValue: event.newValue });
  };
  window.addEventListener("storage", wrapped);
  return () => {
    window.removeEventListener("storage", wrapped);
  };
}

export function readLogoutPending(storage: StorageLike | null = getDefaultStorage()): boolean {
  if (!storage) return false;
  try {
    const val = storage.getItem(LOGOUT_PENDING_STORAGE_KEY);
    return val === "true" || val === "all";
  } catch {
    return false;
  }
}

export function readLogoutPendingEndpoint(
  storage: StorageLike | null = getDefaultStorage()
): LogoutEndpoint {
  if (!storage) return "/api/v1/auth/logout";
  try {
    return storage.getItem(LOGOUT_PENDING_STORAGE_KEY) === "all"
      ? "/api/v1/auth/logout-all"
      : "/api/v1/auth/logout";
  } catch {
    return "/api/v1/auth/logout";
  }
}

export function markLogoutPending(
  storage: StorageLike | null = getDefaultStorage(),
  endpoint: LogoutEndpoint = "/api/v1/auth/logout"
): void {
  if (!storage) return;
  try {
    storage.setItem(
      LOGOUT_PENDING_STORAGE_KEY,
      endpoint === "/api/v1/auth/logout-all" ? "all" : "true"
    );
  } catch {
    // Restricted storage (private mode / quota) must not block fail-closed local sign-out.
  }
}

export function clearLogoutPending(storage: StorageLike | null = getDefaultStorage()): void {
  if (!storage) return;
  try {
    storage.removeItem(LOGOUT_PENDING_STORAGE_KEY);
  } catch {
    // Ignore restricted storage errors.
  }
}

export function broadcastAuthEvent(
  type: "logout" | "logout_confirmed",
  env: CrossTabAuthEnvironment = {}
): void {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  if (storage) {
    try {
      storage.setItem(LOGOUT_EVENT_STORAGE_KEY, `${type}:${Date.now()}`);
    } catch {
      // Ignore restricted storage errors.
    }
  }

  const createChannel = env.createChannel ?? createDefaultChannel;
  let channel: BroadcastChannelLike | null = null;
  try {
    channel = createChannel(AUTH_BROADCAST_CHANNEL_NAME);
    channel?.postMessage({ type, at: Date.now() });
  } catch {
    // BroadcastChannel unavailable or blocked; storage event remains active.
  } finally {
    try {
      channel?.close();
    } catch {
      // Ignore close errors.
    }
  }
}

export function subscribeCrossTabAuth(
  handlers: {
    onRemoteLogout: (pending: boolean) => void;
    onRemoteLogoutConfirmed: () => void;
  },
  env: CrossTabAuthEnvironment = {}
): () => void {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  const addStorageListener = env.addStorageListener ?? addDefaultStorageListener;
  const createChannel = env.createChannel ?? createDefaultChannel;

  const removeStorage = addStorageListener((event) => {
    if (event.key === LOGOUT_PENDING_STORAGE_KEY) {
      if (event.newValue === "true" || event.newValue === "all") {
        handlers.onRemoteLogout(true);
      } else if (event.newValue === null) {
        handlers.onRemoteLogoutConfirmed();
      }
      return;
    }
    if (event.key === LOGOUT_EVENT_STORAGE_KEY && event.newValue) {
      if (event.newValue.startsWith("logout:")) {
        handlers.onRemoteLogout(readLogoutPending(storage));
      } else if (event.newValue.startsWith("logout_confirmed:")) {
        handlers.onRemoteLogoutConfirmed();
      }
    }
  });

  let channel: BroadcastChannelLike | null = null;
  const onChannelMessage = (event: { data: unknown }) => {
    const payload = event.data as { type?: unknown } | null;
    if (!payload || typeof payload !== "object") return;
    if (payload.type === "logout") {
      handlers.onRemoteLogout(readLogoutPending(storage));
    } else if (payload.type === "logout_confirmed") {
      handlers.onRemoteLogoutConfirmed();
    }
  };

  try {
    channel = createChannel(AUTH_BROADCAST_CHANNEL_NAME);
    channel?.addEventListener("message", onChannelMessage);
  } catch {
    channel = null;
  }

  return () => {
    removeStorage();
    if (channel) {
      try {
        channel.removeEventListener("message", onChannelMessage);
        channel.close();
      } catch {
        // Ignore cleanup errors.
      }
    }
  };
}

export async function performInitialSessionCheck(
  callbacks: {
    onLogoutPendingBlocked: (warning: string) => void;
    onAuthenticated: (me: MeResponse) => void;
    onUnauthenticated: () => void;
  },
  env: CrossTabAuthEnvironment = {}
): Promise<"blocked_logout_pending" | "authenticated" | "unauthenticated" | "superseded"> {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  const checkEpoch = getAuthSessionEpoch();

  if (readLogoutPending(storage)) {
    callbacks.onLogoutPendingBlocked(LOGOUT_PENDING_RESTORE_WARNING);
    return "blocked_logout_pending";
  }

  try {
    const res = await apiClient<MeResponse>("/api/v1/auth/me", {
      skipUnauthorizedCallback: true,
    });
    if (checkEpoch !== getAuthSessionEpoch()) {
      return "superseded";
    }
    callbacks.onAuthenticated(res.data);
    try {
      await fetchCsrfToken();
    } catch {
      // CSRF fetch will retry lazily on the first protected mutation.
    }
    return "authenticated";
  } catch {
    if (checkEpoch !== getAuthSessionEpoch()) {
      return "superseded";
    }
    callbacks.onUnauthenticated();
    return "unauthenticated";
  }
}

export async function performExplicitLogin(
  username: string,
  password: string,
  callbacks: {
    onLogoutPendingCleared: () => void;
    onAuthenticated: (session: UserSession) => void;
  },
  env: CrossTabAuthEnvironment = {}
): Promise<{ superseded: boolean }> {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  const loginEpoch = advanceAuthSessionEpoch({ abortInFlight: true });

  // Step 1: POST /api/v1/auth/login with cookies (server revokes any replaced cookie)
  await apiClient<{ expiresAt: string }>("/api/v1/auth/login", {
    method: "POST",
    body: JSON.stringify({ username, password, useCookies: true }),
    skipCsrf: true,
    skipUnauthorizedCallback: true,
  });

  if (loginEpoch !== getAuthSessionEpoch()) {
    return { superseded: true };
  }

  // Only clear logout-pending once server login succeeded and replaced any old cookie.
  clearLogoutPending(storage);
  callbacks.onLogoutPendingCleared();

  // Step 2: Retrieve anti-forgery token bound to the new session cookie
  await fetchCsrfToken();
  if (loginEpoch !== getAuthSessionEpoch()) {
    return { superseded: true };
  }

  // Step 3: Fetch current authenticated identity
  const meRes = await apiClient<MeResponse>("/api/v1/auth/me", {
    skipUnauthorizedCallback: true,
  });
  if (loginEpoch !== getAuthSessionEpoch()) {
    return { superseded: true };
  }

  callbacks.onAuthenticated(mapMeToUserSession(meRes.data, username));

  return { superseded: false };
}

export async function performFailClosedLogout(
  callbacks: {
    onImmediateLocalSignOut: () => void;
    onRevocationConfirmed: () => void;
    onRevocationUnconfirmed: (warning: string) => void;
  },
  env: CrossTabAuthEnvironment = {},
  options: { timeoutMs?: number; endpoint?: LogoutEndpoint } = {}
): Promise<LogoutExecutionResult> {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  const endpoint: LogoutEndpoint = options.endpoint ?? "/api/v1/auth/logout";

  // Synchronous fail-closed state wipe BEFORE any network call:
  // 1) Advance session generation and abort in-flight authenticated requests
  // 2) Clear cached CSRF token (done inside advanceAuthSessionEpoch)
  // 3) Persist non-secret logout-pending marker and notify other tabs
  // 4) Unmount authenticated portal immediately
  const logoutEpoch = advanceAuthSessionEpoch({ abortInFlight: true });
  markLogoutPending(storage, endpoint);
  broadcastAuthEvent("logout", env);
  callbacks.onImmediateLocalSignOut();

  try {
    await apiClient(endpoint, {
      method: "POST",
      timeoutMs: options.timeoutMs ?? LOGOUT_REQUEST_TIMEOUT_MS,
      skipUnauthorizedCallback: true,
    });

    if (logoutEpoch !== getAuthSessionEpoch()) {
      return { revoked: true, superseded: true, warning: null };
    }

    clearLogoutPending(storage);
    broadcastAuthEvent("logout_confirmed", env);
    clearCachedCsrf();
    callbacks.onRevocationConfirmed();
    return { revoked: true, superseded: false, warning: null };
  } catch (err) {
    if (err instanceof ApiError && err.status === 401) {
      if (logoutEpoch !== getAuthSessionEpoch()) {
        return { revoked: true, superseded: true, warning: null };
      }
      clearLogoutPending(storage);
      broadcastAuthEvent("logout_confirmed", env);
      clearCachedCsrf();
      callbacks.onRevocationConfirmed();
      return { revoked: true, superseded: false, warning: null };
    }

    if (logoutEpoch !== getAuthSessionEpoch()) {
      return { revoked: false, superseded: true, warning: null };
    }

    // Keep logout-pending marker so reloads/new tabs cannot silently auto-sign back in.
    markLogoutPending(storage, endpoint);
    callbacks.onRevocationUnconfirmed(LOGOUT_UNCONFIRMED_WARNING);
    return {
      revoked: false,
      superseded: false,
      warning: LOGOUT_UNCONFIRMED_WARNING,
    };
  }
}

export function completeLocalSignOutAfterRevocation(
  env: CrossTabAuthEnvironment = {}
): void {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();
  advanceAuthSessionEpoch({ abortInFlight: true });
  clearLogoutPending(storage);
  broadcastAuthEvent("logout", env);
  broadcastAuthEvent("logout_confirmed", env);
  clearCachedCsrf();
}
