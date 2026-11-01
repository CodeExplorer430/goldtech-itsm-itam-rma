# API contract baseline (proposed)

Base path `/api/v1`, JSON over HTTPS, standard Problem Details errors, correlation IDs, no cross-client database connections. Development health endpoint is currently the only implemented route.

| Capability | Proposed endpoint | Owner |
|---|---|---|
| Create ticket | `POST /api/v1/tickets` | Web |
| Assign/resolve ticket | `POST /api/v1/tickets/{id}/assign`, `/resolve` | WPF |
| Asset registration | `POST /api/v1/assets` | Web/IT-only |
| QR lookup | `GET /api/v1/assets/qr/{opaqueToken}` | Flutter |
| Field note | `POST /api/v1/assets/{id}/inspections` | Flutter |
| Component repair | `POST /api/v1/repairs/{id}/component-changes` | WPF |
| RMA intake | `POST /api/v1/product-service-cases` | Web |
| RMA assessment | `POST /api/v1/product-service-cases/{id}/assessment` | WPF |
| Release/return | `POST /api/v1/product-service-cases/{id}/release` | Web |
| Draft narrative | `POST /api/v1/ai/document-drafts` | Web/WPF |

**All endpoints above are proposed, not implemented.** Resolve auth/session (web vs native), stable IDs, permission rules, state transitions, request validation, idempotency and conflict semantics before implementation. Generate typed clients from reviewed OpenAPI; never hand-maintain mismatched DTOs in three clients.
