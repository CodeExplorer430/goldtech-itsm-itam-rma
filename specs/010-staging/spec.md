# Synthetic staging and integration

Status: user-approved implementation plan, 2026-11-08. Infrastructure/auth/schema merges require separate human review; no production authorization.

Implement the five work packages approved in this conversation: isolated Compose/Caddy staging, reconciliation of existing backend modules, optional local AI and opt-in synthetic remote experiments, guarded Netlify/Render CD, and portable PowerShell operations. Preserve domain ownership and existing contracts. UI belongs to client owners.

Acceptance: only loopback port 3000 published; exact trusted proxy and canonical host; cookie/CSRF and bearer authentication over HTTPS; reviewed separate migrations; synthetic provisioning; non-owner runtime; health/readiness; bounded resources/logging; restore-tested backups; explicit destructive operations. No external exposure without observed tunnel access restrictions. Local HTTPS remains usable without the tunnel.

AI: reuse existing drafting service; no domain writes; remote experiments off by default; confidential text prohibited; exact origins, deadlines, retry/circuit bounds, normalized errors, provenance; unqualified models remain unavailable. Never infer qualification from transport success.

CD: manual immutable approved SHA only, protected environment, secrets server-side, exact-source CI, checksums/provenance, preflight and observed HTTPS smoke, rollback. No resource creation/billing; missing credentials means BLOCKED.

Evidence must distinguish real Windows/Android/browser tests from backend-only verification. Existing module PRs must be reviewed individually; composed historical test success never substitutes for current source gates.

## Amendment 2026-12-09: public synthetic cloud origin

Owner decision: the academic cloud staging origin may be public once security gates pass, with fictional data only. Render Free cannot restrict inbound addresses and the proxy address the application sees is unverified. For Render only, this replaces the "exact trusted proxy" and observed-access-restriction acceptance above; local Compose staging is unchanged.

- Given the configured `Host` and `X-Forwarded-Proto: https` from any peer, the portal, cookie/CSRF and bearer sign-in work.
- Given a wrong `Host` or any other scheme value, the request is refused. Health probes need only the `Host`.
- Spoofed client-address headers are removed and change no decision.
- Sign-ins from all sources share one window of 30 per minute; five failed password checks lock that account's new sign-ins.

Assumptions and residual risk: [docs/security/render-ingress.md](../../docs/security/render-ingress.md).

## Durable local operator release

Miguel authorized the reviewed local operator lane for the Singapore synthetic Neon child and a Free Render service in issue #43. Antigravity coordinates protected-main integration. A release must bind authenticated current-main CI, fresh disposable evidence, a verified registry digest and current security review to the exact Neon and Render resources.

Exercise the Render edge first with isolated synthetic QA accounts. Only after security review may the operator take and restore-check a durable backup, apply the six reviewed migrations under the migration identity, verify runtime grants, and confirm the same 36 accounts, 85 assets, 120 tickets and 24 RMA cases on two seed runs. The workstation authenticates durable evidence and rechecks live state before switching Render to the durable runtime secret. Roll back an unsuccessful cutover by restoring the verified QA configuration or suspending the service. Restore database backups separately and validate them before a recovery cutover.
