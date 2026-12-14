# Staging database runtime grants

The Compose staging initializer creates `goldtech_runtime` with a separate login, database connection access and schema usage. The maintenance job runs `--migrate` with `StagingRuntimeRole=true` using the database owner. It removes the old owner’s default table and sequence grants before applying pending migrations. Afterward it replaces the runtime role’s direct grants on public tables and sequences in one transaction. Repeat the maintenance job on staging databases created before this change, even when no schema migration is pending.

Before migrating an existing staging database, stop application writes, take a private backup and confirm the migration connection uses the role that owns the schema objects and previously granted default privileges. Check the runtime role has no role memberships, object ownership or elevated attributes, and that PUBLIC carries no unexpected grants. The migration reconciles the privileges granted by this staging setup. If ownership or inherited grants differ, review and correct them before serving traffic. Run the API using only the runtime connection. Keep provisioning on the separate operator connection.

| Access | Authorized relations |
|---|---|
| Read only | Migration history and `AspNetRoles` (`AccountAdmin` and ordinary roles seeded by migration/operator only) |
| Read, insert and update (no delete) | `AspNetUsers` (for Identity login, lockout bookkeeping, and `AccountAdmin` provisioning/lifecycle) |
| Read, insert and delete (no update; `AccountAdmin` blocked by DB trigger) | `AspNetUserRoles` — PostgreSQL trigger `trg_guard_account_admin_membership` rejects any `goldtech_runtime` insert, update, or delete targeting the `AccountAdmin` role (`ERRCODE 42501`) |
| Read, insert, update and delete | `AccountCredentials` (hashed single-use activation/reset credentials and retention cleanup) and `Sessions` (including `ReauthenticatedAt` updates and retention cleanup) |
| Read, insert and delete | Idempotency `Commands` records |
| Read, insert and update | Tickets, internal assets, component installations, product service cases and RMA records |
| Read and insert | Ticket/security audit events, diagnoses, draft origins, asset history, inspections, component changes, product service audit events, asset components and customer products |
| Use independently allocated sequences | Asset service tags and product service numbers |

Future tables, sequences and additional operations need a reviewed grant. A failed migration or grant reconciliation blocks runtime restart. Re-run verification on the exact candidate after changing credentials or database ownership. Preserve successful append-only inserts and reject runtime attempts to alter or truncate audit records, write migration history or create permanent schema objects. Retain the backup until health and domain workflow checks pass.

## 2026-12-13 Role Hardening & Effective Privilege Verification (`F-11`, `F-33`)

- `infra/staging/init-runtime.sql` provisions `goldtech_runtime` with explicit `NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS` flags and executes `REVOKE CONNECT, TEMPORARY ON DATABASE ... FROM PUBLIC`.
- Populated preflight, restore, and `infra/cloud/rehearse-migration.sh` require a non-empty, matching `seed_target` marker (failing closed when absent or mismatched) and verify effective privileges across all 22 application/Identity/credential/audit tables (updated 2026-12-14 for `ACC-12`), sequences, `PUBLIC`, role memberships, `TRUNCATE`/`REFERENCES`/`TRIGGER`, and `pg_default_acl`.
- **Post-restore credential invalidation (`ACC-12`):** Following any backup restoration of a populated database, operators must revoke all active `AccountCredentials` and `Sessions` rows before opening traffic so restored backups can never reactivate previously superseded recovery codes or stale sessions.
