const baseUrl = import.meta.env.VITE_API_BASE_URL ?? "https://localhost:7080";

export type HealthResponse = {
  service: string;
  status: string;
  phase: string;
};

export async function checkApiHealth(): Promise<HealthResponse> {
  // Bootstrap-only public liveness path. Never apply this pattern to protected APIs.
  const response = await fetch(`${baseUrl}/health/live`, {
    method: "GET",
    headers: { Accept: "application/json" },
    signal: AbortSignal.timeout(6000),
  });
  if (!response.ok) throw new Error(`Health check failed: HTTP ${response.status}`);
  return (await response.json()) as HealthResponse;
}
