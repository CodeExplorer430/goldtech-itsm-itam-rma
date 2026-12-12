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
    return storage.getItem(LOGOUT_PENDING_STORAGE_KEY) === "true";
  } catch {
    return false;
  }
}

export function markLogoutPending(storage: StorageLike | null = getDefaultStorage()): void {
  if (!storage) return;
  try {
    storage.setItem(LOGOUT_PENDING_STORAGE_KEY, "true");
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
      if (event.newValue === "true") {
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

  callbacks.onAuthenticated({
    id: meRes.data.id,
    roles: meRes.data.roles,
    username,
  });

  return { superseded: false };
}

export async function performFailClosedLogout(
  callbacks: {
    onImmediateLocalSignOut: () => void;
    onRevocationConfirmed: () => void;
    onRevocationUnconfirmed: (warning: string) => void;
  },
  env: CrossTabAuthEnvironment = {},
  options: { timeoutMs?: number } = {}
): Promise<LogoutExecutionResult> {
  const storage = env.storage !== undefined ? env.storage : getDefaultStorage();

  // Synchronous fail-closed state wipe BEFORE any network call:
  // 1) Advance session generation and abort in-flight authenticated requests
  // 2) Clear cached CSRF token (done inside advanceAuthSessionEpoch)
  // 3) Persist non-secret logout-pending marker and notify other tabs
  // 4) Unmount authenticated portal immediately
  const logoutEpoch = advanceAuthSessionEpoch({ abortInFlight: true });
  markLogoutPending(storage);
  broadcastAuthEvent("logout", env);
  callbacks.onImmediateLocalSignOut();

  try {
    await apiClient("/api/v1/auth/logout", {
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
    markLogoutPending(storage);
    callbacks.onRevocationUnconfirmed(LOGOUT_UNCONFIRMED_WARNING);
    return {
      revoked: false,
      superseded: false,
      warning: LOGOUT_UNCONFIRMED_WARNING,
    };
  }
}
