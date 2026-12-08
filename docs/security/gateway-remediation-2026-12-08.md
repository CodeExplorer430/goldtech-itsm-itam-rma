# Staging gateway vulnerability review — 2026-12-08

**Source:** current main `b6c1d2c1349c17f4d940c137863c0a0f7f0ad5ea` plus unmerged local gateway edits. **No staging or public deployment was performed.** The previous main Render image still uses Caddy 2.10.2; its retained scan in the JSON recorded 4 critical and 64 high findings.

The candidate uses official Caddy 2.11.9 Alpine manifest `sha256:003a97808e781aa9f7e75cc2f43d34d461099031faf5e20faefb9f61126836f0` and pins BusyBox 1.37.0-r32, OpenSSL 3.5.10-r0 and zlib 1.4-r0. The final gateway and web images have no critical/high Alpine OS findings. The proposed Render image copies the exact scanned gateway binary and client image.

## Scans of locally rebuilt images

Trivy 0.71.0 scanned the actual images built from the current main source tree. Raw JSON reports and their SHA-256 values are retained in `/tmp` for this session; the sanitized image IDs, report hashes, counts and unresolved advisories are recorded in [gateway-remediation-2026-12-08.json](gateway-remediation-2026-12-08.json).

| Image | Critical | High | Medium | Low | Unknown |
|---|---:|---:|---:|---:|---:|
| API (`sha256:4a9445e8…a53f8f`) | 0 | 0 | 58 | 5 | 0 |
| Gateway (`sha256:84d4a3b5…f65c0e8`) | 0 | 2 | 7 | 0 | 1 |
| Web static + Caddy (`sha256:42983a2d…cecb93910`) | 0 | 2 | 7 | 0 | 1 |
| Composed Render candidate (`sha256:6fdc9bb1…b15c80ad3`) | 0 | 2 | 65 | 5 | 1 |

The two high findings are in Caddy's embedded Go binary: `CVE-2026-116587` (`go-jose/v3` 3.0.5; no patched version listed) and `CVE-2026-78661` (`golang.org/x/net` 0.60.0; Trivy lists 0.62.0 as fixed). The official Caddy 2.11.9 source still carries these versions. The scanner also reports one `UNKNOWN` x/crypto advisory as fixed at `0.58.1-0.20261009181718-2f1f834330b2`. No finding was suppressed. Reachability of the Go advisories through the configured route set has not been established, so treat them as unresolved and keep public exposure disabled.

## Verification

- `STAGING_TEST_ENV=… python3 -m unittest tests.staging.test_compose -v`: **5 passed**; this includes the patched TLS initializer, scoped permissions, and regression coverage for health-proxy header normalization. Cloud release and Vercel policy tests: **17 passed**.
- Caddy 2.11.9 runs as UID 1000 with all capabilities dropped. The staging route configuration validates with STAGING_HOST=localhost:3000; the /health/* proxy now strips client forwarding headers and sets the canonical HTTPS host/protocol. All three Caddyfiles have no caddy fmt --diff changes.
- Docker built the API, gateway, web client and composed Render candidate with source label `b6c1d2c`. CycloneDX SBOM: `/tmp/goldtech-dec-render-b6-final.cdx.json`, SHA-256 `e0e889cba8806143bbad07493e729a2257c34962576c6aeedffe3dabbaddc86f`.

The Render Dockerfile build reports three InvalidDefaultArgInFrom notices because its API, gateway, and web images are required explicit build arguments. The build passed with all three set; adding defaults would risk composing unscanned images.

This is local build and scan evidence only. It does not authorize a Render/Vercel deployment or public tunnel. Provider resource IDs, protected staging credentials and access controls remain unavailable.
