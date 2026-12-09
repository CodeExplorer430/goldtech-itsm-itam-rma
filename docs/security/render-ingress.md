# Public Render ingress (synthetic academic staging)

Status: 2026-12-09. The owner allows a public staging origin after the security gates pass, with fictional data only. Nothing is deployed. This replaces the exact-proxy-address design first proposed in PR #78.

## What the application does

With `RenderIngress__Host` set (not allowed together with `StagingProxy`):

- The `Host` header must equal the configured DNS name. Every path except `/health/*` also needs exactly `X-Forwarded-Proto: https`, which sets the request scheme.
- No client or proxy address is configured or read. `Forwarded`, `X-Forwarded-*`, `X-Original-*`, `X-Real-IP`, `True-Client-IP`, `CF-Connecting-IP` and `X-Correlation-ID` are removed before application code runs.
- Sign-in has one fixed window of 30 requests per minute for all sources together. Identity locks an account out of new sign-ins for five minutes after five failed password checks.
- Portal, static and API responses carry `Strict-Transport-Security: max-age=31536000` and `Content-Security-Policy: frame-ancestors 'none'`. HSTS has no `includeSubDomains` or preload. A browser that has visited refuses plain HTTP for that host name for a year, so keep any reuse of the name on HTTPS. Neither header is sent outside this mode.
- Startup fails for a missing or non-DNS host, or when ASP.NET automatic forwarded headers are enabled.

The figure 30 is an estimate, not a load test. One password check (PBKDF2-SHA512, 100,000 iterations) took about 0.1 s of one core on a development machine, so 30 a minute is about half of a 0.1-CPU instance. Sessions last eight hours, so a demonstration needs far fewer.

## Assumed and NOT yet verified

Verify each on the deployed service before sharing its address.

1. Render's HTTPS load balancer is the only network route to the container, including from other services on Render's private network. A direct caller can send its own `X-Forwarded-Proto`.
2. Render overwrites any visitor-supplied `X-Forwarded-Proto` and delivers the single value `https`. If it appends, every non-health request returns 421.
3. Render health checks send the configured name as `Host`. Render documents that it uses a verified custom domain when one exists and the `onrender.com` name otherwise, so configure the matching name.
4. The free instance can carry the sign-in load above.

## Residual risk accepted by making the origin public

- A stranger can use up the global window with about one request every two seconds, and then nobody can start a new session. Existing sessions keep working.
- A stranger who knows a username can keep that account locked out of new sign-ins. Existing sessions survive the lockout only with the `fix/auth-public-origin` change, which the next two items also assume. Deploy it together with this one.
- Password checks for one username are queued inside the API process, so simultaneous guesses are all counted. This holds for one running instance only. A flood against one username also delays that user's own sign-in.
- Unknown, disabled and locked accounts cost one password verification, like a wrong password. A wrong password on a real account also writes a failure count, so a small timing difference may remain; it was not measured.
- `/health/ready` readiness checks coalesce through an in-process single-flight cache (10 s on ready, 3 s on failure) so repeated HTTP probes do not wake or exhaust Neon PostgreSQL on every request.
- Shared route-class fixed windows cover non-login routes behind Render (`health` 60/min, non-login `/api/*` 240/min, static/portal routes 120/min) strictly by path without branching on unvalidated request credentials. Because no client IP can be trusted without platform allowlists, these windows cap server/DB work globally rather than per visitor; a sustained public flood can still cause HTTP 429 denials for callers sharing the bucket. Provider-level DDoS protection is not verified.
