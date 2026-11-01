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
