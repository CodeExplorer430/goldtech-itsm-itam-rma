#!/usr/bin/env bash
set -euo pipefail

: "${RenderIngress__Host:?canonical Render hostname required}"
: "${RenderIngress__ProxyAddress:?verified Render ingress proxy address required}"
: "${ConnectionStrings__Database:?runtime database connection required}"
export AllowedHosts="$RenderIngress__Host"
export ASPNETCORE_URLS="http://0.0.0.0:${PORT:-10000}"
unset ASPNETCORE_HTTP_PORTS

exec dotnet Goldtech.Api.dll
