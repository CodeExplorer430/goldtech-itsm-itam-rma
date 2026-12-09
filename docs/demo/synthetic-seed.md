# Synthetic staging seed

The seed is a staging operator command for the dedicated `goldtech_synthetic` PostgreSQL database. It creates 36 fictional accounts, 85 assets, 120 tickets and 24 product service cases. Account labels use the reserved `goldtech.example` domain. Data uses English, Filipino and Taglish. This dataset makes no claims about Goldtech's real staff, customers or equipment.

In local mode the command checks the explicit loopback database target against both connection settings, confirms PostgreSQL 18, the runtime identity, the exact `goldtech-synthetic-staging` cluster name and a database marker installed only by `compose.seed.yaml` during fresh local initialization. It also requires the PostgreSQL system identifier read directly through the local Compose container and compares it to the connected database. This prevents an accidental local port-forward from selecting a different cluster. These checks are an operator target guard, not protection against an operator deliberately substituting the expected identifier. Provisioning uses the API's existing operator command. Domain writes use authenticated API endpoints with their normal role, version, idempotency, transition and audit rules. The migration identity is used only for provisioning and read-only seed checks. Timestamps reflect the order of real API commands.

Each record has a deterministic demo label. Before domain writes, the seed rejects unexpected or duplicate prefixed records and reserved-domain accounts. Reruns look up expected labels and inspect current lifecycle state and history before writing. Stable command keys protect bounded API retries. A private credential file and exclusive file lock remain necessary for recovery and prevent simultaneous runs using that file. Keep one file per target and use one operator at a time. Keep the staging instance quiescent while seeding. Existing unrelated rows are preserved.

## Operation

1. Create a private environment file outside the repository with separate migration/runtime passwords and connections. Initialize a fresh local database with `infra/staging/compose.seed.yaml`; this binds port 15432 to `127.0.0.1`, installs the cluster identity and database marker, and leaves the host port off public interfaces. The seed-only network override is needed because Docker internal networks do not publish ports to the host. Run the existing `migrate` maintenance service before seeding. Use Compose's internal `Host=postgres` connections for maintenance; for the local seed process export `ConnectionStrings__Database` and `STAGING_RUNTIME_CONNECTION` with `Host=127.0.0.1;Port=15432`. Keep the database quiescent and use a unique Compose project name. A marker is applied only when PostgreSQL initializes a new volume; an existing database needs an explicit, reviewed local-staging initialization step before this seed will accept it.
2. Build the backend in Release configuration with locked restore.
3. Run the seed with an explicit database target and a new credential file in an owner-only directory outside the repository.

Read the identity from the local container, not through the forwarded port:

```sh
EXPECTED_SYSTEM_IDENTIFIER="$(docker compose -p <unique-project> --env-file /private/staging.env \
  -f infra/staging/compose.yaml -f infra/staging/compose.seed.yaml \
  exec -T postgres psql -XAt -U staging_migrator -d goldtech_synthetic \
  -c 'SELECT system_identifier FROM pg_control_system()')"
python3 scripts/seed-synthetic-staging.py \
  --confirm-target 127.0.0.1:15432/goldtech_synthetic \
  --expected-system-identifier "$EXPECTED_SYSTEM_IDENTIFIER" \
  --credentials /operator-private-directory/seed-accounts.json
```

The credentials file is generated with restrictive permissions. Store it as an operational secret and reuse it when rerunning. Losing it requires the existing operator credential recovery procedure. The command reports counts and statuses without credential values. It never resets a database or changes existing passwords. The assigned technician can inspect demo assets and add component history. Released RMA examples contain a clearly fictional external reference with no signature.

## Separately authorized Neon operation

Use Neon mode only after the owner approves the exact target and the release process verifies migration, backup restoration and runtime grants on it. The operator sets `GOLDTECH_NEON_APPROVED_SEED_TARGET` from that recorded decision. Give `--confirm-target` the same literal `<project-id>/<branch-id>/goldtech_synthetic` as a separate confirmation. This local operator guard does not independently authenticate owner approval or replace deployment evidence.

Set both connection settings to the approved branch's direct endpoint on port 5432. Use the role values from the reviewed database setup and supply the same five connection fields as local mode. The script obtains project, branch, writable endpoint and database metadata using the authenticated Neon CLI. It requires PostgreSQL 18, the exact applied EF migration history from the reviewed checkout, and the same marker in both database sessions. The reviewed database provisioning step sets the sole marker in the operator-owned `goldtech_operations.seed_target` table to `goldtech-neon-synthetic-v1/<project-id>/<branch-id>/goldtech_synthetic`. The seed cannot set this marker. It enforces hostname verification and required channel binding on both drivers.

```sh
python3 scripts/seed-synthetic-staging.py --neon \
  --confirm-target <project-id>/<branch-id>/goldtech_synthetic \
  --credentials /operator-private-directory/seed-accounts.json
```

The Neon path stops before provisioning if it finds unrelated usernames, assets, tickets or customer products, or invalid roles on existing seed accounts. The seed runs the API on loopback with AI disabled. Exercise the full procedure twice on the designated disposable branch first and verify counts plus stable command and audit totals before requesting approval to operate on the durable target.
