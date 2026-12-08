#!/usr/bin/env bash
# Rehearsal uses task-owned PostgreSQL only. Its evidence cannot authorize Render.
set -euo pipefail
umask 077
[[ "${GITHUB_SHA:?}" == "$(git rev-parse HEAD)" ]]
[[ "${GITHUB_RUN_ID:?}" =~ ^[1-9][0-9]*$ && "${GITHUB_RUN_ATTEMPT:?}" == 1 ]]
work=$(mktemp -d "${RUNNER_TEMP:?}/goldtech-migration.XXXXXX")
name="goldtech-migrate-${work##*.}"
name=${name,,}
db="$name-db"
image="$name-api"
network_created=false
db_created=false
image_created=false
cleanup() {
    if "$db_created"; then docker rm -f -v "$db" >/dev/null; fi
    if "$network_created"; then docker network rm "$name" >/dev/null; fi
    if "$image_created"; then docker image rm "$image" >/dev/null; fi
    rm -rf -- "$work"
}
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
SELECT NOT has_schema_privilege('goldtech_runtime','public','CREATE')
  AND NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
      WHERE n.nspname='public' AND c.relowner='goldtech_runtime'::regrole)
  AND NOT EXISTS (SELECT FROM unnest(ARRAY[
      'Events','SecurityEvents','Diagnoses','DraftOrigins','AssetHistory',
      'AssetInspections','ComponentChanges','ProductServiceEvents']) AS audit(name)
      WHERE has_table_privilege('goldtech_runtime',format('public.%I',audit.name),
            'UPDATE,DELETE,TRUNCATE'))
  AND NOT pg_has_role('goldtech_runtime','postgres','MEMBER')
  AND has_table_privilege('goldtech_runtime','public.\"Events\"','SELECT')
  AND has_table_privilege('goldtech_runtime','public.\"Events\"','INSERT')
  AND NOT has_table_privilege('goldtech_runtime','public.\"Events\"','UPDATE,DELETE,TRUNCATE')
  AND NOT has_table_privilege('goldtech_runtime','public.\"__EFMigrationsHistory\"','INSERT,UPDATE,DELETE,TRUNCATE')
  AND NOT EXISTS (SELECT FROM pg_roles WHERE rolname='goldtech_runtime'
      AND (rolsuper OR rolcreaterole OR rolcreatedb OR rolbypassrls))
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
