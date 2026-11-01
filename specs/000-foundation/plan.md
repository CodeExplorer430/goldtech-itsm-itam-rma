# SPEC-000 Technical plan

**Decision:** ASP.NET Core 10 API modular monolith; PostgreSQL with EF Core 10/Npgsql planned; React/Vite web, WPF UI Fluent technician desktop, Flutter Material 3 field app; isolated Ollama model for AI documentation drafts. All communication over HTTPS. No offline sync.

## Delivery sequence

1. Bootstrap repo/toolchains/CI and domain ownership agreement.
2. Design identity/session, resource ownership and authorization; publish OpenAPI v1.
3. First vertical slice: web ticket → WPF work log/resolve → web status.
4. Asset registration → QR field note → WPF component service trace.
5. External product RMA intake → WPF assessment → web release record.
6. Printable reports and human-approved AI narrative proposals.
7. Threat checks, integration, deployment rehearsal, handover.

## Failure/rollback

Restore from verified backup before data migration. UI errors cannot partially commit ticket/asset changes. Concurrent writes return conflict. AI outage isolated; user may write manually. Technical approval records preserve external signatures.

## Interfaces and boundaries

Details in `docs/api/api-contract.md`, ADRs and `docs/security/threat-model.md`. Auth provider, SQL schema and PDF library remain pending spec approval; do not implement by assumption.
