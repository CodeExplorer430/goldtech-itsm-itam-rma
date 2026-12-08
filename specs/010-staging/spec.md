# Synthetic staging and integration

Status: user-approved implementation plan, 2026-11-08. Infrastructure/auth/schema merges require separate human review; no production authorization.

Implement the five work packages approved in this conversation: isolated Compose/Caddy staging, reconciliation of existing backend modules, optional local AI and opt-in synthetic remote experiments, guarded Netlify/Render CD, and portable PowerShell operations. Preserve domain ownership and existing contracts. UI belongs to client owners.

Acceptance: only loopback port 3000 published; exact trusted proxy and canonical host; cookie/CSRF and bearer authentication over HTTPS; reviewed separate migrations; synthetic provisioning; non-owner runtime; health/readiness; bounded resources/logging; restore-tested backups; explicit destructive operations. No external exposure without observed tunnel access restrictions. Local HTTPS remains usable without the tunnel.

AI: reuse existing drafting service; no domain writes; remote experiments off by default; confidential text prohibited; exact origins, deadlines, retry/circuit bounds, normalized errors, provenance; unqualified models remain unavailable. Never infer qualification from transport success.

CD: manual immutable approved SHA only, protected environment, secrets server-side, exact-source CI, checksums/provenance, preflight and observed HTTPS smoke, rollback. No resource creation/billing; missing credentials means BLOCKED.

Evidence must distinguish real Windows/Android/browser tests from backend-only verification. Existing module PRs must be reviewed individually; composed historical test success never substitutes for current source gates.
