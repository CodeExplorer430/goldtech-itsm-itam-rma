# Logical architecture

One ASP.NET Core 10 process, authoritative PostgreSQL and private attachment storage. Candidate modules: Identity, Helpdesk, Internal Assets, Repairs, External Product Service/RMA, Reporting/Audit, AI Documentation.

Module boundaries are enforced in code using application-service interfaces and internal data rules; do not prematurely introduce microservices, message brokers, CQRS or synchronous cross-service calls.

Business transactions occur at API/service layer. Authorization is resource-scoped, not UI-dependent. Return 409 on concurrent updates rather than silently overwriting. No direct access to PostgreSQL by WPF, browser, Flutter, or Ollama.

Scaffolding currently exposes **only** the `/health/live` endpoint and development OpenAPI. All modules above are design targets, not implemented features.
