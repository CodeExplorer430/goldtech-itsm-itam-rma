# Public Render ingress (synthetic academic staging)

Status: 2026-12-12. The owner allows a public staging origin after the security gates pass, with fictional data only. Nothing is deployed automatically. This documents the Render public-ingress mode alongside the exact-proxy `StagingProxy` mode.

## What the application does

With `RenderIngress__Host` set (not allowed together with `StagingProxy`):

- The `Host` header must equal the configured DNS name. Every path except exact `/health/live` and `/health/ready` also requires `X-Forwarded-Proto: https`, which sets the request scheme.
- No client or proxy address is configured or read. `Forwarded`, `X-Forwarded-*`, `X-Original-*`, `X-Real-IP`, `True-Client-IP`, `CF-Connecting-IP` and `X-Correlation-ID` are removed before application code runs.
- Sign-in (`POST /api/v1/auth/login`, with trailing slashes normalized) has one fixed window of 30 requests per minute for all sources together. Identity locks an account out of new sign-ins for five minutes after five failed password checks.
- Exact `GET`/`HEAD` `/health/live` and `/health/ready` bypass fixed-window rate-limit exhaustion so public traffic cannot starve Render health probes; liveness performs zero I/O and `/health/ready` coalesces database checks behind an in-process single-flight cache (10 s on ready, 3 s on failure). Unmatched `/health/*` paths are routed into the anonymous rate-limit bucket rather than health exemption.
- Pre-authentication anonymous `/api/*` requests, requests carrying unknown/fake credentials, and unmatched `/health/*` paths (including multi-slash variants such as `/health/ready//` or `/api/v1/auth/login//`) share a dedicated 60/min anonymous bucket. Only requests carrying a valid-length credential whose SHA-256 hash is tracked in the bounded in-memory `ActiveSessionRateLimitIndex` (4096-entry cap, routing hint only; `SessionAuth` still validates every request against PostgreSQL) bypass the anonymous bucket into post-auth rate limiting, so fake `Bearer` or cookie floods cannot starve signed-in users.
- After authentication, signed-in `/api/*` callers are rate-limited per authenticated `NameIdentifier` (120/min general API, 20/min `/api/v1/ai/*`, 30/min `/api/v1/reports/*` and report routes) under a finite 240/min global authenticated safety cap. All HTTP 429 rejections emit an RFC-compliant `Retry-After` header and `application/problem+json` body (`code: "rate_limited"`).
- Portal, static and API responses carry `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Permissions-Policy: camera=(), microphone=(), geolocation=()`, `Cache-Control: no-store`, `Strict-Transport-Security: max-age=31536000`, and strict `Content-Security-Policy: default-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; font-src 'self'; form-action 'self'`. HSTS has no `includeSubDomains` or preload. A browser that has visited refuses plain HTTP for that host name for a year, so keep any reuse of the name on HTTPS. HSTS and CSP are sent only in Render ingress mode; `nosniff`, `Referrer-Policy`, `Permissions-Policy`, `Cache-Control: no-store`, Kestrel `AddServerHeader = false`, and the 1 MiB `MaxRequestBodySize` limit apply unconditionally in every mode.
- OpenAPI (`/openapi/v1.json`) is never exposed in Render ingress mode, and outside Render ingress is enabled only in `Development` or when `OpenApi:Enabled=true`.
- Startup fails for a missing or non-DNS host, or when ASP.NET automatic forwarded headers are enabled.

The figure 30 is an estimate, not a load test. One password check (PBKDF2-SHA512, 100,000 iterations) took about 0.1 s of one core on a development machine, so 30 a minute is about half of a 0.1-CPU instance. Sessions last eight hours, so a demonstration needs far fewer.

Under `StagingProxy` (when an exact trusted reverse proxy IP is known), `ForwardedHeaders.XForwardedFor | XForwardedProto | XForwardedHost` is enabled with `ForwardLimit = 1` and exact `KnownProxies = [proxy]`, allowing per-visitor single-hop IP isolation for login and anonymous buckets while ignoring client-spoofed upstream `X-Forwarded-For` entries.

## Assumed and NOT yet verified

Verify each on the deployed service before sharing its address.

1. Render's HTTPS load balancer is the only network route to the container, including from other services on Render's private network. A direct caller can send its own `X-Forwarded-Proto`.
2. Render overwrites any visitor-supplied `X-Forwarded-Proto` and delivers the single value `https`. If it appends, every non-health request returns 421.
3. Render health checks send the configured name as `Host` on `/health/live` or `/health/ready`. Render documents that it uses a verified custom domain when one exists and the `onrender.com` name otherwise, so configure the matching name.
4. The free instance can carry the sign-in and authenticated API load above.

## Residual risk accepted by making the origin public (free-tier Render)

- Because Render free-tier does not provide a verified static proxy allowlist for trusting visitor IPs, pre-auth buckets (`login` 30/min, `portal` 120/min, and `anonymous /api/*` 60/min) are shared across all visitors.
- A stranger can exhaust the global 30/min login window with roughly one request every two seconds, preventing new sign-ins until the next window; existing sessions keep working.
- Fake/unknown `Bearer` headers and `__Host-Goldtech` cookies are confined to the 60/min anonymous bucket and cannot starve active signed-in sessions. Residual edge case: immediately after an instance restart, a pre-existing valid session's first request passes through the anonymous bucket until `SessionAuth` verifies it against PostgreSQL and refreshes the in-memory routing index. Per-visitor isolation requires an edge WAF/CDN or a known-IP reverse proxy (`StagingProxy`, which normalizes IPv6 `/64` prefixes across 4096 bounded stripes).
- A stranger who knows a username can keep that account locked out of new sign-ins for five minutes after five failed guesses. Existing sessions survive lockout.
- Password checks for one username are queued inside the API process, and rate-limit counters are in-process only. Both assume a single running Render instance.
- Unknown, disabled and locked accounts cost one password verification, like a wrong password. A wrong password on a real account also writes a failure count, so a small timing difference may remain; it was not measured.
- Provider-level L7 DDoS protection on Render free tier is not verified.
