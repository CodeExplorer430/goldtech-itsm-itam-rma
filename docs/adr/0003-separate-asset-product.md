# ADR-0003 — Internal assets are not external products

**Status:** Adopted by development team. **Date:** 2026-11-01.

InternalAsset has Goldtech-owned custody, component movement and service-tag semantics. CustomerProduct/ServiceCase/RMA represent externally owned servicing; repair may link to either context, with explicit type/foreign keys and unique constraints. Alternative one generic `Equipment` table rejected because it conflates owner, custody and warranty workflows.
