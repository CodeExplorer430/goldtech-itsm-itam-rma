# PostgreSQL backend integration tests

Set `ConnectionStrings__Database` to an isolated, disposable PostgreSQL database whose name ends in `_test`. The fixture refuses other database names, applies committed migrations, and creates unique synthetic users for each run. It does not delete existing databases or tables.

Run `dotnet test tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj -c Release` from the repository root. Tests use an in-process HTTPS server and real PostgreSQL; the collection runs sequentially. Authentication, lifecycle transactions, optimistic concurrency, retry idempotency, database audit protection and the published OpenAPI contract are exercised.

Contract mismatch diagnostics are written to `runtime-openapi.json` in the ignored test output directory. Update the published snapshot only after reviewing the actual API change.

Diagnosis tests require technician verification for the current work cycle and prove that reopening or changed findings invalidates the prior verification without deleting history. Retry and session tests exercise duplicate races, expired retry keys, session expiry, lockout, and concurrent logout. The migration regression creates a uniquely named schema, seeds the initial migration, upgrades it, verifies preservation and model parity, and drops only that test-owned schema in cleanup.
