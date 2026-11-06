# Academic pilot backend operations

**Development only.** These commands operate on a project-owned, synthetic database. They are not permission to access Goldtech production infrastructure. Review migrations and auth/schema changes before merge; do not place credentials, real employee/customer data or company archives in fixtures, command output or tracked files.

## Prerequisites and startup

Use the SDK pinned by `global.json`, Docker Compose and a trusted local HTTPS development certificate. Restore with `dotnet restore src/Goldtech.Api/Goldtech.Api.csproj --locked-mode`. The API requires `ConnectionStrings__Database`; it fails startup without it. Migrations are explicit, never applied automatically during normal startup.

For a new development database, set `POSTGRES_DB` and `POSTGRES_USER` to synthetic project-specific names. Read a local database password without echoing it, start only this project's service, then set the API connection:

```bash
export POSTGRES_DB=goldtech_pilot
export POSTGRES_USER=goldtech_pilot
read -rs -p 'Local database password: ' POSTGRES_PASSWORD
export POSTGRES_PASSWORD
docker compose up -d postgres
export ConnectionStrings__Database="Host=localhost;Port=5432;Database=$POSTGRES_DB;Username=$POSTGRES_USER;Password=$POSTGRES_PASSWORD"
dotnet run --project src/Goldtech.Api --no-launch-profile -- --migrate
```

Use a strong locally generated password without connection-string delimiters, or inject a correctly escaped connection string through a local secret store. Never commit it. `--migrate` applies pending EF migrations and exits. Review generated SQL before applying to any existing database.

## Provision synthetic pilot users

Run once per distinct synthetic account. The username and password come from environment variables; role defaults to Requester and may be Requester, Technician or Supervisor. The command creates an account rather than updating existing accounts. Password requirements include at least 12 characters plus Identity's default complexity rules. No public registration or HTTP role editor is exposed.

```bash
export GOLDTECH_PILOT_USERNAME=synthetic-requester
export GOLDTECH_PILOT_ROLE=Requester
read -rs -p 'Synthetic account password: ' GOLDTECH_PILOT_PASSWORD
export GOLDTECH_PILOT_PASSWORD
dotnet run --project src/Goldtech.Api --no-launch-profile -- --provision
unset GOLDTECH_PILOT_PASSWORD
```

Provision separate Technician and Supervisor accounts for lifecycle exercises. Do not grant Supervisor merely to bypass failed authorization tests. Account disablement and security-stamp changes invalidate existing sessions; no public account-administration endpoint is supplied by this slice.

## Serve and verify

For direct local hosting, configure and trust the .NET development certificate on the development machine, then bind HTTPS:

```bash
dotnet dev-certs https --trust
dotnet run --project src/Goldtech.Api --no-launch-profile --urls https://localhost:7443
```

Use `/health/live` for process liveness, `/health/ready` for database and migration readiness, and `/openapi/v1.json` for the generated contract. Readiness returns 503 when the database cannot be reached or migrations are pending. Browser cookie login must send `Origin: https://localhost:7443`, then obtain `/api/v1/auth/csrf`; keep cookies and supply `X-CSRF-TOKEN` on mutations. Native login returns an opaque bearer token. See `docs/api/api-contract.md` for operations, retries and errors.

The optional Compose API profile exposes loopback HTTP as a development transport. The API rejects business requests over this HTTP binding; only health/OpenAPI inspection is useful until TLS is configured. It is not a complete browser-cookie/TLS deployment; use direct HTTPS above for browser session checks. Reverse-proxy deployment requires separately reviewed TLS, forwarded-header trust and secret injection configuration.

Run `python3 scripts/verify.py --scope bootstrap`, backend build/format gates and PostgreSQL integration tests using the documented CI settings. Inspect actual results; bootstrap is neither compilation nor acceptance proof. Existing WPF Windows CI establishes only its executed checks. Web/WPF/Android client integration and cross-platform AC-01 remain unverified until their owners execute and record them.

## Backup, rollback and cleanup

Before changing a populated development database, make an operator-controlled PostgreSQL backup into private storage, verify restore into a separate fresh database and retain the previous application artifact. Do not include backups in Git or CI artifacts. A restore test is required evidence before approving a real pilot deployment.

The initial migration has no existing-schema compatibility promise. For a failed schema change, stop writes and inspect impact; restore into a fresh database and repoint configuration only after verification. Do not run down-migrations, drop databases or delete volumes as an automatic rollback. No production rollback or restore has been tested by this document.

Stop only project-owned services with `docker compose stop`; preserve `pgdata` unless its removal is explicitly authorized with backup/impact assessment. Clear password/token environment variables when finished. Never use global Docker prune commands for project cleanup.

## Same-origin HTTPS web development proxy

Client owners can apply this example to their Vite configuration; this document does not edit their application. Serve the browser at `https://localhost:5173` and the API at `https://localhost:7443`. Both hops use trusted localhost certificates. Keep certificate/key files outside the repository and configure their absolute paths through local environment variables. Node must trust the backend issuer, for example by starting Vite with `NODE_EXTRA_CA_CERTS` pointing to the trusted development CA certificate. Trust the same CA in the browser; do not set `NODE_TLS_REJECT_UNAUTHORIZED=0` or `secure:false`.

```ts
import { readFileSync } from 'node:fs';
import { defineConfig } from 'vite';

export default defineConfig({
  server: {
    host: 'localhost',
    port: 5173,
    strictPort: true,
    https: {
      key: readFileSync(process.env.GOLDTECH_WEB_TLS_KEY!),
      cert: readFileSync(process.env.GOLDTECH_WEB_TLS_CERT!),
    },
    proxy: {
      '/api': {
        target: 'https://localhost:7443',
        changeOrigin: false,
        secure: true,
        xfwd: false,
      },
    },
  },
});
```

Use relative `/api/v1/...` fetch URLs, same-origin credentials and the anti-forgery flow. `changeOrigin:false` preserves browser Host (`localhost:5173`) while the proxy connects to the backend over verified HTTPS, so the unchanged Origin matches the API's observed HTTPS scheme and Host. Keep the URL path unchanged. Do not rewrite Origin or use wildcard forwarded-header trust to make login pass. This local TLS-to-TLS arrangement does not require forwarded headers. If the deployed topology differs, review its exact proxy addresses, Host restrictions and trust configuration separately. The backend still owns all authorization. See [Vite server options](https://vite.dev/config/server-options) for HTTPS and proxy configuration.

To exercise the real HTTPS proxy path after a Release build and explicit migrations, point `ConnectionStrings__Database` at an isolated disposable database whose name ends in `_test`, then run:

```bash
node scripts/smoke-same-origin.mjs
```

This script provisions a synthetic account in that database and writes a synthetic ticket. It uses local ports 17443/17444, generates temporary per-run self-signed localhost TLS material, explicitly trusts that certificate for both client/proxy connections, preserves Host and Origin, and verifies upstream TLS. It exercises cookie login, JSON CSRF retrieval, rejected/accepted writes and logout revocation. It stops its API/proxy and removes its temporary TLS files; synthetic database rows remain for the operator to manage. Do not point it at shared or real-data databases. This is a transport/session smoke check, not browser UI or cross-platform acceptance; no smoke result is claimed until its command actually passes.

## Runtime database login and migration operator

The earlier single-user Compose example bootstraps a local database; its PostgreSQL bootstrap user is not an acceptable runtime identity. Before shared pilot use, separate the migration operator/schema owner from the API login. Run `--migrate` only with the operator's connection string, verify grants after each migration, then replace `ConnectionStrings__Database` with the nonowner runtime connection before serving. Do not inject the operator connection into the long-running API container. Protect provisioning credentials separately and run provisioning through the operator-controlled process rather than exposing role administration over HTTP.

The runtime login must be NOSUPERUSER, NOCREATEDB, NOCREATEROLE and NOBYPASSRLS; it must not own the database/schema/tables or inherit/set-role into the owner. Grant only database CONNECT, schema USAGE, required table privileges and sequence USAGE. Do not grant schema CREATE, table ownership, TRUNCATE, TRIGGER, grant options or role administration. Do not use broad default grants for every future table. Review [PostgreSQL GRANT semantics](https://www.postgresql.org/docs/18/sql-grant.html), including inherited and PUBLIC privileges; removing a direct grant alone does not remove access inherited elsewhere.

Use the actual migration table names when applying operator-reviewed grants. The required privilege categories are:

| Objects | Runtime rights |
|---|---|
| `__EFMigrationsHistory` | SELECT for readiness; no mutation |
| Identity users/roles/mappings | SELECT; only user UPDATE required for password-attempt/lockout bookkeeping; account/role creation stays operator-controlled |
| Tickets | SELECT, INSERT, UPDATE; no DELETE |
| Sessions | SELECT, INSERT, DELETE; no ownership/DDL |
| Commands (idempotency results) | SELECT, INSERT, DELETE for retry expiry replacement |
| Events, SecurityEvents, Diagnoses | SELECT, INSERT only; never UPDATE, DELETE or TRUNCATE |
| Generated identity sequences used by inserts | USAGE; no schema/sequence ownership |

`Diagnoses` retains `{id,ticketId,workCycle,verifiedBy,text,evidence,at}` revisions. Immutable audit/diagnosis protections are not a substitute for separating owner and runtime roles: an owner or superuser can change those protections. Verify with the runtime login that permitted ticket/auth operations pass, while ALTER/DROP, trigger changes, TRUNCATE and mutation of immutable history fail. Record actual evidence rather than inferring it from configuration. Table-specific grants must be revisited if a future implementation adds required operations; do not grant blanket UPDATE/DELETE to silence a failure.
