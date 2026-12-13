#!/usr/bin/env bash
# Runs a backend checkout (normally current main) for desktop E2E tests. Throwaway and loopback-only.
#   composed-backend.sh up   <backend-source-dir> <state-dir>   build, migrate, provision 6 synthetic users, start API + fake model
#   composed-backend.sh env  <state-dir>                         print the environment for `dotnet test --filter Kind=Integration`
#   composed-backend.sh down <state-dir>                         stop API + stub, remove the container, delete secrets
# <backend-source-dir> is a checkout of the backend under test; record its SHA with the results. Secrets (database password, shared test password) live only in <state-dir>/secrets.env (0600).
# Uses its own container name and ports; never touches other containers or ~/.wine. The model runtime is replaced by
# fake-ollama.py: AI success-path results are therefore NOT evidence of real model behaviour.
set -euo pipefail

CONTAINER=goldtech-wpf-it-pg
PG_PORT=55432
API_PORT=17443
MODEL_PORT=11435
HERE=$(dirname "$(readlink -f "$0")")
cmd=${1:?usage: composed-backend.sh up|env|down ...}

port_free() { ! (ss -ltn "sport = :$1" | grep -q LISTEN); }

case "$cmd" in
up)
  SRC=$(readlink -f "${2:?backend source dir}")
  mkdir -p "${3:?state dir}"
  STATE=$(readlink -f "$3")
  chmod 700 "$STATE"
  for p in $PG_PORT $API_PORT $MODEL_PORT; do port_free "$p" || { echo "port $p is in use" >&2; exit 1; }; done
  if [ ! -f "$STATE/secrets.env" ]; then
    (umask 077; printf 'DBPW=%s\nAPPPW=%s\n' "$(openssl rand -hex 16)" "Aa1!$(openssl rand -hex 12)" > "$STATE/secrets.env")
  fi
  set -a; . "$STATE/secrets.env"; set +a
  docker run -d --name "$CONTAINER" --label purpose=goldtech-wpf-integration \
    -e POSTGRES_DB=goldtech_it -e POSTGRES_USER=goldtech_it -e "POSTGRES_PASSWORD=$DBPW" \
    -p "127.0.0.1:$PG_PORT:5432" postgres:18.7@sha256:64c8b0d31e4ab6ea665e8426ea406a94bf52de3c05b3a4a8bf713704eefa9328 >/dev/null
  for _ in $(seq 1 60); do docker exec "$CONTAINER" pg_isready -U goldtech_it -d goldtech_it >/dev/null 2>&1 && break; sleep 1; done
  export ConnectionStrings__Database="Host=127.0.0.1;Port=$PG_PORT;Database=goldtech_it;Username=goldtech_it;Password=$DBPW"
  dotnet publish "$SRC/src/Goldtech.Api/Goldtech.Api.csproj" -c Release --self-contained false -p:UseAppHost=false -o "$STATE/api" >"$STATE/publish.log" 2>&1 \
    || { tail -20 "$STATE/publish.log" >&2; exit 1; }
  dotnet "$STATE/api/Goldtech.Api.dll" --migrate >"$STATE/migrate.log" 2>&1 || { tail -20 "$STATE/migrate.log" >&2; exit 1; }
  for pair in it-requester:Requester it-supervisor:Supervisor it-technician:Technician it-technician2:Technician it-assetadmin:AssetAdmin it-servicestaff:ServiceStaff; do
    GOLDTECH_PILOT_USERNAME=${pair%%:*} GOLDTECH_PILOT_ROLE=${pair##*:} GOLDTECH_PILOT_PASSWORD=$APPPW \
      dotnet "$STATE/api/Goldtech.Api.dll" --provision >>"$STATE/provision.log" 2>&1 || { tail -5 "$STATE/provision.log" >&2; exit 1; }
  done
  if [ ! -f "$STATE/cert.pem" ]; then
    openssl req -x509 -newkey rsa:2048 -nodes -keyout "$STATE/key.pem" -out "$STATE/cert.pem" -days 2 \
      -subj "/CN=localhost" -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" 2>/dev/null
  fi
  chmod 600 "$STATE/key.pem"
  python3 "$HERE/fake-ollama.py" --port "$MODEL_PORT" >"$STATE/model.log" 2>&1 &
  echo $! >"$STATE/model.pid"
  ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS="https://127.0.0.1:$API_PORT" \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$STATE/cert.pem" ASPNETCORE_Kestrel__Certificates__Default__KeyPath="$STATE/key.pem" \
    Ai__OllamaUrl="http://127.0.0.1:$MODEL_PORT" Ai__Model=test-double \
    nohup dotnet "$STATE/api/Goldtech.Api.dll" >"$STATE/api.log" 2>&1 &
  echo $! >"$STATE/api.pid"
  for _ in $(seq 1 40); do
    if curl -fsS --cacert "$STATE/cert.pem" "https://localhost:$API_PORT/health/ready" >/dev/null 2>&1; then echo "composed backend ready"; exit 0; fi
    sleep 1
  done
  tail -20 "$STATE/api.log" >&2
  echo "API did not become ready" >&2
  exit 1
  ;;
env)
  STATE=$(readlink -f "${2:?state dir}")
  . "$STATE/secrets.env"
  # Printed for `eval` in the caller's shell only; nothing is written to the repository.
  printf 'export GOLDTECH_API_URL=https://localhost:%s/\nexport GOLDTECH_IT_PASSWORD=%q\nexport GOLDTECH_IT_TLS_CERT=%s\nexport GOLDTECH_IT_COMPOSED=1\n' \
    "$API_PORT" "$APPPW" "$STATE/cert.pem"
  ;;
down)
  STATE=$(readlink -f "${2:?state dir}")
  for f in api model; do
    if [ -f "$STATE/$f.pid" ]; then kill "$(cat "$STATE/$f.pid")" 2>/dev/null || true; fi
  done
  docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
  rm -f "$STATE/secrets.env" "$STATE/key.pem" "$STATE/cert.pem"
  echo "stopped; secrets and key removed (logs kept in $STATE)"
  ;;
*)
  echo "unknown command $cmd" >&2
  exit 2
  ;;
esac
