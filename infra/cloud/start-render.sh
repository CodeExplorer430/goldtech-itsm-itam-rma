#!/usr/bin/env bash
set -euo pipefail

: "${StagingProxy__Host:?canonical Render hostname required}"
: "${ConnectionStrings__Database:?runtime database connection required}"
export AllowedHosts="$StagingProxy__Host"
export StagingProxy__Address=127.0.0.1

# Both processes run with the non-root API image identity. The API stays on loopback.
dotnet Goldtech.Api.dll &
api=$!
caddy run --config /etc/caddy/Caddyfile --adapter caddyfile &
gateway=$!
trap 'kill "$api" "$gateway" 2>/dev/null || true' EXIT
trap 'exit 143' TERM
trap 'exit 130' INT
wait -n "$api" "$gateway"
exit 1
