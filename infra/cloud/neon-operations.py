#!/usr/bin/env python3
"""Rehearse Goldtech migration and encrypted restore on an expiring Neon child."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import stat
import subprocess
import sys
import tempfile
from urllib.parse import unquote, urlsplit

from infra.cloud import populated_backup as _backup
from infra.cloud.populated_snapshot import RUNTIME_PRIVILEGE_MATRIX


PROJECT = "proud-union-14853659"
DURABLE = "br-cold-surf-bi7vni8w"
PRODUCTION = "br-billowing-bar-bi2x7s9z"
PREFIX = "goldtech-migration-rehearsal-"
DATABASE = "goldtech_synthetic"
OWNER = "goldtech_synthetic_owner"
RUNTIME = "goldtech_runtime"
class RehearsalError(ValueError):
    """An operator-facing failure with a sanitized message."""


ROOT = Path(__file__).resolve().parents[2]
POSTGRES = "postgres:18.4-alpine@sha256:9a8afca54e7861fd90fab5fdf4c42477a6b1cb7d293595148e674e0a3181de15"
HISTORY = """SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY 1"""
AUDIT = ("Events", "SecurityEvents", "Diagnoses", "DraftOrigins", "AssetHistory",
         "AssetInspections", "ComponentChanges", "ProductServiceEvents")


def require(condition, message):
    if not condition:
        raise RehearsalError(message)


def run(args, label, *, env=None, data=None, timeout=180):
    try:
        return subprocess.run(args, check=True, capture_output=True, input=data, env=env,
                              timeout=timeout).stdout
    except subprocess.CalledProcessError as error:
        state = re.search(rb"(?m)^ERROR:  ([0-9A-Z]{5}):", error.stderr or b"")
        suffix = f" (SQLSTATE {state[1].decode()})" if state else ""
        raise RehearsalError(f"{label} failed{suffix}") from None
    except (subprocess.SubprocessError, OSError):
        raise RehearsalError(f"{label} failed") from None


def neon(*args):
    return json.loads(run(["neon", *args, "--output", "json"], "Neon lookup"))


def verify_branch(branch, branch_id):
    expires = branch.get("expires_at")
    require(isinstance(expires, str)
            and datetime.fromisoformat(expires) > datetime.now(timezone.utc)
            and branch["id"] == branch_id and branch_id not in (DURABLE, PRODUCTION)
            and branch["parent_id"] == DURABLE
            and branch["name"].startswith(PREFIX), "Expected an unexpired rehearsal child of the staging branch")


def connection(url, host, role):
    parsed = urlsplit(url.strip())
    require(parsed.scheme == "postgresql" and parsed.hostname == host and parsed.port in (None, 5432)
            and parsed.username == role and parsed.path == f"/{DATABASE}" and not parsed.fragment
            and bool(parsed.password), "Neon credential does not match the discovered direct endpoint")
    return dict(PGHOST=host, PGPORT="5432", PGDATABASE=DATABASE, PGUSER=role,
                PGPASSWORD=unquote(parsed.password), PGSSLMODE="verify-full",
                PGSSLROOTCERT="system", PGCHANNELBINDING="require", PGGSSENCMODE="disable",
                PGCONNECT_TIMEOUT="20")


def pg_env(config):
    return {k: v for k, v in os.environ.items() if not k.startswith("PG")} | config


def sql(config, query, label="PostgreSQL assertion"):
    return run(["psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=verbose"], label,
               env=pg_env(config), data=query.encode()).decode().strip()


def credentials(branch, host, role):
    url = run(["neon", "connection-string", branch, "--project-id", PROJECT,
               "--database-name", DATABASE, "--role-name", role, "--ssl", "verify-full"],
              "Neon credential resolution").decode()
    return connection(url, host, role)


def manifest_exists(config):
    return sql(config, """SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL;""") == "t"


def require_empty_database(config):
    sql(config, """
        DO $$
        DECLARE relation record; rows_found bigint;
        BEGIN
          IF EXISTS (SELECT 1 FROM pg_largeobject_metadata) THEN
            RAISE EXCEPTION 'disposable source database is not empty';
          END IF;
          IF EXISTS (
            SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'f' AND n.nspname <> 'information_schema'
              AND n.nspname !~ '^pg_'
          ) THEN
            RAISE EXCEPTION 'disposable source database has foreign tables';
          END IF;
          IF EXISTS (
            SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'S' AND n.nspname <> 'information_schema'
              AND n.nspname !~ '^pg_'
          ) THEN
            RAISE EXCEPTION 'disposable source database is not empty';
          END IF;
          FOR relation IN
            SELECT n.nspname, c.relname FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p', 'm') AND n.nspname <> 'information_schema'
              AND n.nspname !~ '^pg_'
          LOOP
            EXECUTE format('SELECT count(*) FROM %I.%I', relation.nspname, relation.relname)
              INTO rows_found;
            IF rows_found > 0 THEN
              RAISE EXCEPTION 'disposable source database is not empty';
            END IF;
          END LOOP;
        END $$;
    """, "Verify disposable source database is empty")


def dump_scopes(config):
    scopes = ["--schema=public"]
    if sql(config, "SELECT to_regnamespace('goldtech_operations') IS NOT NULL;") == "t":
        scopes.append("--schema=goldtech_operations")
    return scopes


def snapshot(config):
    schema = run(["pg_dump", "--schema-only", "--no-acl", "--no-owner", *dump_scopes(config)],
                 "Schema verification", env=pg_env(config))
    return normalized_schema(schema), sql(config, HISTORY + ";") if manifest_exists(config) else ""


def normalized_schema(schema):
    return [line for line in schema.splitlines()
            if line and not line.startswith((b"--", b"\\restrict ", b"\\unrestrict ", b"SET "))]


def backup_restore(config, archive, passphrase, *, verify_data=False):
    require(re.match(rb"pg_dump \(PostgreSQL\) 18\.", run(["pg_dump", "--version"], "PostgreSQL client version")),
            "Put the PostgreSQL 18 client tools first on PATH")
    try:
        secret = _backup.load_separate_recovery_key(archive, passphrase)
    except (ValueError, OSError) as error:
        raise RehearsalError(str(error) if isinstance(error, ValueError) else "Invalid recovery key location") from None
    # Plaintext is held in memory and sent to the restore container over stdin.
    dump = run(["pg_dump", "--format=custom", "--no-acl", "--no-owner", *dump_scopes(config)],
               "Direct TLS PostgreSQL backup", env=pg_env(config))
    try:
        encrypted = _backup.gpg_symmetric(secret, dump, decrypt=False)
    except ValueError as error:
        raise RehearsalError(str(error)) from None
    with archive.open("xb") as file:
        os.fchmod(file.fileno(), 0o600)
        file.write(encrypted)
    try:
        recovered = _backup.gpg_symmetric(secret, archive.read_bytes(), decrypt=True)
    except ValueError as error:
        raise RehearsalError(str(error)) from None
    require(recovered == dump, "Recovered backup differs from original archive")

    nonce = secrets.token_hex(16)
    name = "goldtech-neon-restore-" + nonce
    label = "org.goldtech.restore-run"
    container_id = None
    try:
        created = run(["docker", "create", "--name", name, "--label", f"{label}={nonce}",
                       "--network", "none", "-e", "POSTGRES_HOST_AUTH_METHOD=trust", POSTGRES],
                      "Create isolated restore container").decode().strip()
        require(re.fullmatch(r"[0-9a-f]{64}", created), "Restore container returned an invalid ID")
        container_id = created
        run(["docker", "start", container_id], "Start isolated restore container")
        local = ["docker", "exec", "-i", container_id]
        # The init server accepts sockets before bootstrap is complete. TCP is final-server-only.
        run([*local, "sh", "-ec",
             'for i in $(seq 1 30); do pg_isready -h 127.0.0.1 -U postgres >/dev/null && exit 0; sleep 1; done; exit 1'],
            "Restore database readiness")
        run([*local, "psql", "-Xq", "-v", "ON_ERROR_STOP=1", "-U", "postgres",
             "-c", "DROP SCHEMA public RESTRICT"], "Prepare empty isolated restore schema")
        run([*local, "pg_restore", "--exit-on-error", "--no-acl", "--no-owner",
             "-U", "postgres", "-d", "postgres"], "Restore encrypted backup", data=recovered)
        restored_schema = run([*local, "pg_dump", "--schema-only", "--no-acl", "--no-owner",
                               *dump_scopes(config), "-U", "postgres"], "Restored schema verification")
        if verify_data:
            data_args = ["--data-only", "--inserts", "--no-acl", "--no-owner", *dump_scopes(config)]
            source_data = run(["pg_dump", *data_args], "Source data verification", env=pg_env(config))
            restored_data = run([*local, "pg_dump", *data_args, "-U", "postgres"], "Restored data verification")
            require(sorted(normalized_schema(source_data)) == sorted(normalized_schema(restored_data)),
                    "Restored data differs from the source")
        source_schema, source_history = snapshot(config)
        restored_history = ""
        if source_history:
            restored_history = run([*local, "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
                                    "-U", "postgres", "-c", HISTORY], "Restored migration history").decode().strip()
        require(normalized_schema(restored_schema) == source_schema and source_history == restored_history,
                "Restored schema or EF history differs from the source")
    finally:
        if container_id is None:
            # Creation may have succeeded before the CLI returned its ID.
            matches = run(["docker", "ps", "-aq", "--no-trunc", "--filter", f"label={label}={nonce}"],
                          "Find this run's restore container").decode().splitlines()
            require(len(matches) <= 1 and all(re.fullmatch(r"[0-9a-f]{64}", item) for item in matches),
                    "Unexpected restore container inventory")
            container_id = matches[0] if matches else None
        if container_id is not None:
            run(["docker", "rm", "-fv", container_id], "Restore container cleanup")
    return hashlib.sha256(archive.read_bytes()).hexdigest()


def _terminate_migration_backend(config, mig_app_name):
    require(re.fullmatch(r'goldtech-mig-[0-9a-f]{32}', mig_app_name), 'Invalid migration application_name')
    sql(config, f"""
        SELECT pg_terminate_backend(pid, 5000)
        FROM pg_stat_activity
        WHERE datname = '{DATABASE}'
          AND pid <> pg_backend_pid()
          AND usename = '{OWNER}'
          AND application_name = '{mig_app_name}';
    """, "Terminate timed-out rehearsal migration backend")


def migrate(args, config):
    nonce = secrets.token_hex(16)
    container_name = "goldtech-mig-" + nonce
    mig_app_name = container_name
    escaped = {k: '"' + v.replace('"', '""') + '"' for k, v in config.items()}
    conn = (f'Host={escaped["PGHOST"]};Database={DATABASE};Username={OWNER};'
            f'Password={escaped["PGPASSWORD"]};Application Name={mig_app_name};'
            'SSL Mode=VerifyFull;Channel Binding=Require;'
            'GSS Encryption Mode=Disable;Include Error Detail=false')
    env = pg_env({}) | {"ConnectionStrings__Database": conn, "StagingRuntimeRole": "true"}
    if not args.image:
        run(["dotnet", str(args.dll.resolve()), "--migrate"], "EF migration and runtime grants", env=env)
        return
    require(re.fullmatch(r"[a-z0-9./_-]+@sha256:[a-f0-9]{64}", args.image),
            "Expected an immutable migration image reference")
    label = "goldtech.migration-run"
    container_id = None
    failed_or_interrupted = False
    try:
        created = run(
            ["docker", "create", "--name", container_name,
             "--label", "goldtech.operation=neon-rehearsal-migrate",
             "--label", f"{label}={nonce}",
             "--entrypoint", "dotnet",
             "-e", "ConnectionStrings__Database", "-e", "StagingRuntimeRole",
             args.image, "Goldtech.Api.dll", "--migrate"],
            "Create EF migration container", env=env, timeout=60,
        ).decode("ascii").strip()
        require(re.fullmatch(r"[0-9a-f]{64}", created), "Migration container returned an invalid ID")
        container_id = created
        run(["docker", "start", "-a", container_id], "EF migration and runtime grants", env=env, timeout=300)
    except BaseException:
        failed_or_interrupted = True
        raise
    finally:
        target = container_id
        if target is None:
            try:
                matches = run(
                    ["docker", "ps", "-aq", "--no-trunc", "--filter", f"label={label}={nonce}"],
                    "Find migration container", env=env, timeout=30,
                ).decode("ascii").splitlines()
                if len(matches) == 1 and re.fullmatch(r"[0-9a-f]{64}", matches[0]):
                    target = matches[0]
            except RehearsalError:
                pass
        try:
            run(["docker", "rm", "-fv", target or container_name], "Migration container cleanup", env=env, timeout=60)
        except RehearsalError:
            pass
        if failed_or_interrupted:
            try:
                _terminate_migration_backend(config, mig_app_name)
            except RehearsalError:
                pass


def runtime_assertions(runtime):
    matrix = ",".join(
        f"('{name}', {str(sel).lower()}, {str(ins).lower()}, {str(upd).lower()}, {str(del_).lower()})"
        for name, sel, ins, upd, del_ in RUNTIME_PRIVILEGE_MATRIX
    )
    policy = f"""
        SELECT current_user = '{RUNTIME}'
          AND current_database() = '{DATABASE}'
          AND NOT (rolsuper OR rolinherit OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
          AND NOT EXISTS (SELECT 1 FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member WHERE r.rolname = current_user)
          AND NOT has_schema_privilege('public', 'public', 'CREATE')
          AND NOT has_schema_privilege('public', 'CREATE')
          AND has_schema_privilege('public', 'USAGE')
          AND NOT has_schema_privilege('public', 'goldtech_operations', 'USAGE,CREATE')
          AND NOT has_schema_privilege('goldtech_operations', 'CREATE')
          AND to_regclass('goldtech_operations.seed_target') IS NOT NULL
          AND NOT has_table_privilege('goldtech_operations.seed_target', 'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
          AND NOT has_database_privilege('public', current_database(), 'CONNECT')
          AND NOT has_database_privilege('public', current_database(), 'TEMPORARY')
          AND NOT has_database_privilege(current_database(), 'CREATE')
          AND NOT has_database_privilege(current_database(), 'TEMPORARY')
          AND NOT EXISTS (
            SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
             WHERE n.nspname IN ('public', 'goldtech_operations') AND pg_has_role(c.relowner, 'MEMBER'))
          AND NOT EXISTS (
            SELECT FROM pg_default_acl d CROSS JOIN LATERAL aclexplode(d.defaclacl) a
             WHERE a.grantee = 0 OR a.grantee = current_user::regrole)
          AND NOT EXISTS (
            SELECT FROM (VALUES {matrix}) AS m(name, sel, ins, upd, del)
             WHERE to_regclass(format('public.%I', m.name)) IS NULL
                OR has_table_privilege(format('public.%I', m.name), 'SELECT') IS DISTINCT FROM m.sel
                OR has_table_privilege(format('public.%I', m.name), 'INSERT') IS DISTINCT FROM m.ins
                OR has_table_privilege(format('public.%I', m.name), 'UPDATE') IS DISTINCT FROM m.upd
                OR has_table_privilege(format('public.%I', m.name), 'DELETE') IS DISTINCT FROM m.del
                OR has_table_privilege(format('public.%I', m.name), 'TRUNCATE,REFERENCES,TRIGGER'))
          AND NOT EXISTS (
            SELECT FROM unnest(ARRAY['AssetServiceTags','product_service_number']) AS seq(name)
             WHERE to_regclass(format('public.%I', seq.name)) IS NULL
                OR NOT has_sequence_privilege(format('public.%I', seq.name), 'USAGE')
                OR has_sequence_privilege(format('public.%I', seq.name), 'SELECT,UPDATE'))
        FROM pg_roles WHERE rolname=current_user;
    """
    require(sql(runtime, policy) == "t", "Runtime role privilege check failed")


def eligible_backup_directory(path):
    require(path.is_absolute() and path.is_dir() and not path.is_symlink(),
            "Use an existing absolute owner-only backup directory")
    info = path.stat()
    require(info.st_uid == os.getuid() and stat.S_IMODE(info.st_mode) == 0o700,
            "Backup directory must be owned by the operator with mode 0700")
    return Path(tempfile.mkdtemp(prefix="neon-rehearsal-", dir=path))


def rehearse(args):
    require(re.fullmatch(r"br-[a-z0-9-]+", args.branch) and args.branch not in (DURABLE, PRODUCTION),
            "Durable staging and production are forbidden rehearsal targets")
    project = neon("projects", "get", PROJECT)
    require(project["id"] == PROJECT and project["pg_version"] == 18
            and project["region_id"] == "aws-ap-southeast-1", "Unexpected staging Neon project")
    result = neon("branches", "get", args.branch, "--project-id", PROJECT)
    verify_branch(result, args.branch)
    endpoints = neon("api", f"/projects/{PROJECT}/endpoints")["endpoints"]
    matching = [e for e in endpoints if e["branch_id"] == args.branch and e["type"] == "read_write"]
    require(len(matching) == 1, "Expected one direct read-write endpoint for the rehearsal branch")
    host = matching[0]["host"]
    require(host.endswith(".neon.tech") and "-pooler." not in host, "Expected the direct Neon endpoint")

    owner = credentials(args.branch, host, OWNER)
    identity = sql(owner, """SELECT current_database(), current_user,
        current_setting('server_version_num'), current_setting('transaction_read_only');""")
    database, role, version, read_only = identity.split("|")
    require(database == DATABASE and role == OWNER and version.startswith("18") and read_only == "off",
            "Unexpected database identity or version")
    require_empty_database(owner)

    backups = eligible_backup_directory(args.backup_directory)
    passphrase = Path(args.recovery_key)
    try:
        _backup.load_separate_recovery_key(backups / "pre-migration.dump.gpg", passphrase)
    except (ValueError, OSError) as error:
        raise RehearsalError(str(error) if isinstance(error, ValueError) else "Invalid --recovery-key path") from None
    require(sql(owner, f"SELECT to_regrole('{RUNTIME}') IS NULL;") == "t",
            "Expected a fresh branch without the runtime role")
    pre = backup_restore(owner, backups / "pre-migration.dump.gpg", passphrase)

    runtime_password = secrets.token_hex(24)
    marker = f"goldtech-neon-synthetic-v1/{PROJECT}/{args.branch}/{DATABASE}"
    sql(owner, f"""
        BEGIN;
        CREATE ROLE {RUNTIME} LOGIN PASSWORD '{runtime_password}' NOINHERIT
            NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
        REVOKE CREATE ON SCHEMA public FROM PUBLIC;
        GRANT CONNECT ON DATABASE {DATABASE} TO {RUNTIME};
        GRANT USAGE ON SCHEMA public TO {RUNTIME};
        CREATE SCHEMA goldtech_operations;
        REVOKE ALL ON SCHEMA goldtech_operations FROM PUBLIC;
        CREATE TABLE goldtech_operations.seed_target (
            singleton boolean PRIMARY KEY CHECK (singleton),
            marker text NOT NULL
        );
        INSERT INTO goldtech_operations.seed_target VALUES (true, '{marker}');
        GRANT USAGE ON SCHEMA goldtech_operations TO {RUNTIME};
        GRANT SELECT ON goldtech_operations.seed_target TO {RUNTIME};
        COMMIT;
    """, "Create rehearsal runtime role and marker")
    for _ in range(2):
        migrate(args, owner)
    expected = sorted(path.stem for path in (ROOT / "src/Goldtech.Api/Data/Migrations").glob("20*.cs")
                      if ".Designer." not in path.name)
    runtime = owner | {"PGUSER": RUNTIME, "PGPASSWORD": runtime_password}
    ids = sql(runtime, HISTORY + ";").splitlines()
    require(expected and ids == expected, "EF migration history differs from approved source")
    require(sql(runtime, "SELECT marker FROM goldtech_operations.seed_target WHERE singleton;") == marker,
            "Seed marker mismatch")
    runtime_assertions(runtime)
    post = backup_restore(owner, backups / "post-migration.dump.gpg", passphrase)
    return {"mode": "disposable_rehearsal", "project_id": PROJECT, "branch_id": args.branch,
            "database": DATABASE, "postgres_version_num": version, "archive_sha256": pre,
            "post_migration_archive_sha256": post, "restore_verified": True,
            "runtime_grants_verified": True, "migrations": ids}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--branch", required=True)
    parser.add_argument("--backup-directory", required=True, type=Path)
    parser.add_argument("--recovery-key", required=True, type=Path)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--image")
    source.add_argument("--dll", type=Path)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        print(json.dumps(rehearse(args), sort_keys=True))
    except (ValueError, TypeError, KeyError, OSError) as error:
        reason = str(error) if isinstance(error, RehearsalError) else type(error).__name__
        print("Neon rehearsal halted:", reason, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
