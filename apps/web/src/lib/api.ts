const baseUrl = import.meta.env.VITE_API_BASE_URL ?? "";

export type HealthResponse = {
  status: "up" | "ready" | "maintenance_bootstrap" | string;
};

export interface CheckApiHealthOptions {
  retries?: number;
  retryDelayMs?: number;
  timeoutMs?: number;
}

const RETRYABLE_HEALTH_STATUSES = new Set([502, 503, 504]);

function waitMs(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export async function checkApiHealth(
  options: CheckApiHealthOptions = {}
): Promise<HealthResponse> {
  const retries = options.retries ?? 1;
  const retryDelayMs = options.retryDelayMs ?? 800;
  const timeoutMs = options.timeoutMs ?? 12000;

  let lastError: unknown;

  for (let attempt = 0; attempt <= retries; attempt++) {
    const controller = new AbortController();
    const timeoutId = setTimeout(() => controller.abort(), timeoutMs);

    try {
      // Bootstrap-only public liveness path. Never apply this pattern to protected APIs.
      const response = await fetch(`${baseUrl}/health/live`, {
        method: "GET",
        headers: { Accept: "application/json" },
        credentials: "include",
        cache: "no-store",
        signal: controller.signal,
      });

      if (response.ok) {
        return (await response.json()) as HealthResponse;
      }

      const httpError = new Error(`Health check failed: HTTP ${response.status}`);
      lastError = httpError;

      if (attempt < retries && RETRYABLE_HEALTH_STATUSES.has(response.status)) {
        if (retryDelayMs > 0) await waitMs(retryDelayMs);
        continue;
      }

      throw httpError;
    } catch (err) {
      lastError = err;
      if (
        err instanceof Error &&
        err.message.startsWith("Health check failed: HTTP ") &&
        !RETRYABLE_HEALTH_STATUSES.has(
          Number(err.message.replace("Health check failed: HTTP ", ""))
        )
      ) {
        throw err;
      }
      if (attempt < retries) {
        if (retryDelayMs > 0) await waitMs(retryDelayMs);
        continue;
      }
      throw lastError;
    } finally {
      clearTimeout(timeoutId);
    }
  }

  throw lastError;
}
