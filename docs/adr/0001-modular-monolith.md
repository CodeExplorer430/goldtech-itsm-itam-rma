# ADR-0001 — API-first modular monolith

**Status:** Adopted by development team; pending client review. **Date:** 2026-11-01.

Context: three independent clients need consistent state, audit, access and ownership. Decision: one ASP.NET Core 10 API process, relational PostgreSQL and internal modules. Clients use HTTPS only. Alternative considered: microservices (rejected for coordination/operational costs), independent databases (rejected for inconsistency). Consequence: simpler pilot/recovery; module boundaries must be maintained in code. Verify deployment host later.
