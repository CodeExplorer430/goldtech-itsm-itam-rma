# SPEC-002 — Technical plan

## Architecture and relevant ADRs

ADR-0002 (platform ownership), ADR-0005 (WPF + Fluent). Three projects under `apps/desktop/`:
- `Goldtech.Desktop.Core` (`net10.0`): models, API ports, typed `HttpClient` implementation, view models (CommunityToolkit.Mvvm), error mapping. No WPF dependency so it builds and tests on Linux CI/dev hosts.
- `Goldtech.Desktop.Core.Tests` (`net10.0`, xUnit).
- `Goldtech.Desktop` (`net10.0-windows`): WPF-UI shell, views, DI host (Microsoft.Extensions.Hosting).

## API contract / schema / data ownership

Consumes the proposed `/api/v1` contract. Missing endpoints are listed in `apps/desktop/docs/contract-requests.md`. Models in Core are a hand-written placeholder to be replaced by a client generated from reviewed OpenAPI once published (isolated behind `ITicketApi`).

## Authorization, validation, concurrency and audit

Server authoritative. Client: ETag/If-Match, idempotency key per submission, ProblemDetails mapping (401/403/404/409/422/network/timeout), in-memory token via `ISessionProvider`.

## Dependencies and infrastructure

NuGet: WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting/Http, xUnit. Root `global.json` pins SDK 10.0.100 with `latestPatch`, which rejects installed 10.0.403; handled by local untracked override and a request to the owner (not edited here).

## Tests and observable evidence

Unit tests on view models with mocked API (labelled `Kind=Mock`). Windows CI job builds WPF project and runs Core tests. Interactive Windows UI validation is a stated coverage gap until a Windows environment is available.

## Rollout/rollback, migrations and operational impact

Client only; no migrations. Rollback = revert PR.

## Alternative designs and trade-offs

Single WPF project (rejected: untestable on Linux). Generated client now (rejected: no OpenAPI exists).
