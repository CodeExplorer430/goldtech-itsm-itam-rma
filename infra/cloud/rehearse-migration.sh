#!/usr/bin/env bash
# Rehearsal uses task-owned PostgreSQL only. Its evidence cannot authorize Render.
set -euo pipefail
umask 077
[[ "${GITHUB_SHA:?}" == "$(git rev-parse HEAD)" ]]
[[ "${GITHUB_RUN_ID:?}" =~ ^[1-9][0-9]*$ && "${GITHUB_RUN_ATTEMPT:?}" == 1 ]]
runner_temp_real=$(cd "${RUNNER_TEMP:?}" && pwd -P)
work=$(mktemp -d "${runner_temp_real}/goldtech-migration.XXXXXX")
name="goldtech-migrate-${work##*.}"
name=${name,,}
db="$name-db"
image="$name-api"
network_created=false
db_created=false
image_created=false
cleanup() {
    local status=$?
    set +e
    if "$db_created"; then
        docker rm -f -v "$db" >/dev/null || echo "cleanup warning: failed to remove container $db" >&2
    fi
    if "$network_created"; then
        docker network rm "$name" >/dev/null || echo "cleanup warning: failed to remove network $name" >&2
    fi
    if "$image_created"; then
        docker image rm "$image" >/dev/null || echo "cleanup warning: failed to remove image $image" >&2
    fi
    if [[ -n "${work:-}" && -d "$work" && ! -L "$work" ]]; then
        local work_parent
        work_parent=$(dirname -- "$work")
        if [[ "$work_parent" == "$runner_temp_real" && "$(basename -- "$work")" == goldtech-migration.* ]]; then
            rm -rf -- "$work" || echo "cleanup warning: failed to remove ephemeral dir $work" >&2
        else
            echo "cleanup warning: refusing to remove unexpected path $work" >&2
        fi
    fi
    exit "$status"
}
trap 'exit 130' INT
trap 'exit 143' TERM
trap cleanup EXIT

docker build --quiet --label "org.opencontainers.image.revision=$GITHUB_SHA" \
    -t "$image" -f infra/staging/Dockerfile.api .
image_created=true
image_id=$(docker image inspect "$image" --format '{{.Id}}')
postgres=$(sed -nE 's/^    image: (postgres:18[^ ]+)$/\1/p' infra/staging/compose.yaml)
[[ "$postgres" =~ ^postgres:18.*@sha256:[0-9a-f]{64}$ ]]
docker network create --internal "$name" >/dev/null
network_created=true
owner_pass=$(openssl rand -hex 24)
runtime_pass=$(openssl rand -hex 24)
printf '%s\n' "POSTGRES_PASSWORD=$owner_pass" "POSTGRES_RUNTIME_PASSWORD=$runtime_pass" \
    'POSTGRES_DB=goldtech_synthetic' > "$work/postgres.env"
docker run -d --name "$db" --network "$name" --env-file "$work/postgres.env" \
    -v "$PWD/infra/staging/init-runtime.sql:/docker-entrypoint-initdb.d/10-runtime.sql:ro" "$postgres" >/dev/null
db_created=true
for i in {1..60}; do
    if docker exec -e PGPASSWORD="$owner_pass" "$db" psql -XAt -h 127.0.0.1 -U postgres -d goldtech_synthetic \
        -c "SELECT rolname FROM pg_roles WHERE rolname='goldtech_runtime'" 2>/dev/null | grep -qx goldtech_runtime; then break; fi
    [[ $i != 60 ]]
    sleep 1
done
sql() { docker exec "$db" psql -XAtq -v ON_ERROR_STOP=1 -U postgres -d "$1" -c "$2"; }
sql goldtech_synthetic "CREATE TABLE rehearsal_backup_marker (value integer PRIMARY KEY); INSERT INTO rehearsal_backup_marker VALUES (18)"
openssl rand -hex 32 > "$work/key"
docker exec "$db" pg_dump -U postgres -Fc goldtech_synthetic |
    openssl enc -aes-256-cbc -pbkdf2 -salt -pass "file:$work/key" -out "$work/backup.enc"
backup_digest=$(sha256sum "$work/backup.enc" | cut -d ' ' -f 1)
sql postgres 'CREATE DATABASE rehearsal_restore'
openssl enc -d -aes-256-cbc -pbkdf2 -pass "file:$work/key" -in "$work/backup.enc" |
    docker exec -i "$db" pg_restore -U postgres --exit-on-error --single-transaction -d rehearsal_restore
[[ "$(sql rehearsal_restore 'SELECT value FROM rehearsal_backup_marker')" == 18 ]]
sql goldtech_synthetic 'DROP TABLE rehearsal_backup_marker'

printf '%s\n' "ConnectionStrings__Database=Host=$db;Database=goldtech_synthetic;Username=postgres;Password=$owner_pass;GSS Encryption Mode=Disable" \
    'StagingRuntimeRole=true' > "$work/migrate.env"
docker run --rm --network "$name" --env-file "$work/migrate.env" "$image_id" --migrate > "$work/migrate.log" 2>&1
sql goldtech_synthetic 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1' > "$work/ids"
find src/Goldtech.Api/Data/Migrations -maxdepth 1 -name '[0-9]*.Designer.cs' -printf '%f\n' |
    sed 's/\.Designer\.cs$//' | LC_ALL=C sort > "$work/expected"
[[ -s "$work/expected" ]]
cmp "$work/expected" "$work/ids"
[[ "$(docker exec -e PGPASSWORD="$runtime_pass" "$db" psql -XwAt -h 127.0.0.1 \
    -U goldtech_runtime -d goldtech_synthetic -c 'SELECT current_user')" == goldtech_runtime ]]
[[ "$(sql goldtech_synthetic "
SELECT NOT has_schema_privilege('public','public','CREATE')
  AND NOT has_schema_privilege('goldtech_runtime','public','CREATE')
  AND has_schema_privilege('goldtech_runtime','public','USAGE')
  AND NOT has_database_privilege('public','goldtech_synthetic','CONNECT')
  AND NOT has_database_privilege('public','goldtech_synthetic','TEMPORARY')
  AND NOT has_database_privilege('goldtech_runtime','goldtech_synthetic','CREATE')
  AND NOT has_database_privilege('goldtech_runtime','goldtech_synthetic','TEMPORARY')
  AND has_database_privilege('goldtech_runtime','goldtech_synthetic','CONNECT')
  AND NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
      WHERE n.nspname='public' AND c.relowner='goldtech_runtime'::regrole)
  AND NOT EXISTS (SELECT FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.member
      WHERE r.rolname='goldtech_runtime')
  AND EXISTS (SELECT FROM pg_roles WHERE rolname='goldtech_runtime'
      AND rolcanlogin AND NOT (rolsuper OR rolinherit OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls))
  AND NOT EXISTS (
      SELECT FROM pg_default_acl d
      JOIN pg_namespace n ON n.oid = d.defaclnamespace
      CROSS JOIN LATERAL aclexplode(d.defaclacl) a
      WHERE n.nspname = 'public'
        AND (a.grantee = 0 OR a.grantee = 'goldtech_runtime'::regrole))
  AND NOT EXISTS (
      SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'public' AND c.relkind IN ('r','p')
        AND CASE WHEN c.relkind IN ('r','p')
                 THEN has_table_privilege('public', c.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                 ELSE false END)
  AND NOT EXISTS (
      SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'public' AND c.relkind = 'S'
        AND CASE WHEN c.relkind = 'S'
                 THEN has_sequence_privilege('public', c.oid, 'USAGE,SELECT,UPDATE')
                 ELSE false END)
  AND NOT EXISTS (
      SELECT FROM (VALUES
          ('__EFMigrationsHistory', true, false, false, false),
          ('AspNetRoles', true, false, false, false),
          ('AspNetUserRoles', true, true, false, true),
          ('AspNetUsers', true, true, true, false),
          ('AccountCredentials', true, true, true, true),
          ('Sessions', true, true, true, true),
          ('Commands', true, true, false, true),
          ('Tickets', true, true, true, false),
          ('InternalAssets', true, true, true, false),
          ('ComponentInstallations', true, true, true, false),
          ('ProductServiceCases', true, true, true, false),
          ('RmaRecords', true, true, true, false),
          ('Events', true, true, false, false),
          ('SecurityEvents', true, true, false, false),
          ('Diagnoses', true, true, false, false),
          ('DraftOrigins', true, true, false, false),
          ('AssetHistory', true, true, false, false),
          ('AssetInspections', true, true, false, false),
          ('ComponentChanges', true, true, false, false),
          ('ProductServiceEvents', true, true, false, false),
          ('AssetComponents', true, true, false, false),
          ('CustomerProducts', true, true, false, false)
      ) AS m(name, sel, ins, upd, del)
      WHERE has_table_privilege('goldtech_runtime', format('public.%I', m.name), 'SELECT') IS DISTINCT FROM m.sel
         OR has_table_privilege('goldtech_runtime', format('public.%I', m.name), 'INSERT') IS DISTINCT FROM m.ins
         OR has_table_privilege('goldtech_runtime', format('public.%I', m.name), 'UPDATE') IS DISTINCT FROM m.upd
         OR has_table_privilege('goldtech_runtime', format('public.%I', m.name), 'DELETE') IS DISTINCT FROM m.del
         OR has_table_privilege('goldtech_runtime', format('public.%I', m.name), 'TRUNCATE,REFERENCES,TRIGGER'))
  AND NOT EXISTS (
      SELECT FROM unnest(ARRAY['AssetServiceTags','product_service_number']) AS seq(name)
      WHERE NOT has_sequence_privilege('goldtech_runtime', format('public.%I', seq.name), 'USAGE')
         OR has_sequence_privilege('goldtech_runtime', format('public.%I', seq.name), 'SELECT,UPDATE'))
")" == t ]]
python3 - "$image_id" "$backup_digest" "$work/ids" <<'PY'
import json
import os
from pathlib import Path
import sys

image, backup, ids = sys.argv[1:]
result = dict(lane='disposable', source_sha=os.environ['GITHUB_SHA'],
              image_config_digest=image, database='goldtech_synthetic',
              run_id=int(os.environ['GITHUB_RUN_ID']), run_attempt=1,
              backup_sha256=backup, restore_verified=True, runtime_grants_verified=True,
              migration_ids=Path(ids).read_text().splitlines())
(Path(os.environ['RUNNER_TEMP']) / 'migration-evidence.json').write_text(
    json.dumps(result, indent=2) + '\n')
print('Disposable migration, encrypted backup restore, and runtime grant checks passed.')
PY
