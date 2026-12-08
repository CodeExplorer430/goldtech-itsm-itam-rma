# Synthetic cloud staging review — updated 2026-12-09

## Source and decision state

Current `main` is `847b04c296c7372723e7669d4b71e6e4bfa4b6f5`; all five required main-push workflows passed. PR #76 has been updated onto this main; latest-head checks remain a merge prerequisite. The requester ticket privacy change (#77, merged as `847b04c`) has Miguel's exact-SHA synthetic-staging approval recorded on [issue #43](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7523206551). That approval is limited to the requester data boundary; it does not approve public ingress or broader authentication assumptions.

PR #78 (`f376ce2`) remains draft. It removes the unsupported Free-tier `ipAllowList` setting and documents public Render ingress; current-head and merge-tree checks pass. No Goldtech Render service or protected staging environment exists. No deploy has been attempted.

The independent review reproduced a false success in PR #76’s local JSON-only Render evidence checker. That checker was removed and Render remains fail-closed. There is no migration workflow/artifact yet; a future verifier must fetch authenticated GitHub run metadata and its artifact and bind it to independently configured provider/database identities.

## Decision and evidence

| Boundary | Current evidence | Remaining gate |
| --- | --- | --- |
| Authentication and exposure | Opaque expiring sessions; strict browser cookie, exact-origin and CSRF checks; native bearer revocation; current main/post-merge workflows pass | Eligible human technical review of session scheme and proxy/client-IP trust before public staging |
| Requester visibility | Requesters read intake/status/resolution only; technical details and diagnosis IDs withheld; technical history filtered before page boundaries | PR #77 approval recorded; clients must consume the merged contract |
| Managed database | Six EF migrations, TLS, runtime grants, and dump/restore checked on disposable Neon branch | Review target identity and backup evidence before any durable migration; no destructive reset |
| Hosted AI | Synthetic-only policy; HF account reports `$0` prepaid and no verified included inference capacity | Keep provider disabled; no hosted requests until capacity, permissions and model qualification are demonstrated |

Current source artifacts for `847b04c` are in [workflow run 48105037634](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48105037634). Windows ZIP is unsigned; Android APK is test-signed. Checksums and provenance are in the packet linked above. Neither package is a production release.

## Deployment checklist

1. Verify the final image digest and fresh vulnerability scan before staging; previous local candidate scan is not current-main image evidence.
2. Verify Render account/service identity, free quota and public ingress posture. Free service is publicly reachable; do not place private database or model services on public ingress.
3. Bind Neon project/branch/database identifiers across backup, migration and runtime configuration. Use direct TLS for migration and pooled traffic only after compatibility checks; runtime identity remains non-owner.
4. Capture authenticated HTTPS cookie/CSRF, native bearer revocation, cross-user privacy and readiness evidence on the actual deployed endpoint.
5. Record rollback behavior against the additive schema before the academic demo. Never reset a durable database to seed fixtures.

## Current limits

No Render service is deployed. Durable Neon is unmigrated and unseeded. Public ingress, broad session/auth review, actual deployed HTTPS behavior, production signing, interactive Windows UI and physical Android acceptance remain unresolved. No public release or production readiness is claimed.

## Migration artifact rehearsal

`staging-migrate.yml` dispatches on verified current main and uses an isolated
PostgreSQL 18 container. It restores an encrypted pre-migration backup, checks
EF history and runtime grants, and uploads a manifest marked `disposable`.
The backup and its key are ephemeral in this rehearsal. The image config digest
identifies the local build. A durable release requires an immutable registry
manifest digest and a retained encrypted backup with separately protected keys.

`infra.cloud.migration_artifact.verify` retrieves run and artifact metadata
from the repository's authenticated Actions API and verifies the downloaded
ZIP digest. A deployment caller must supply the expected target through
protected configuration plus its own run ID and attempt. Render still refuses
deployment. Durable migration requires verified environment protection,
target-specific authorization, and a producer that uses authenticated Neon
metadata and saves the backup to the approved operations store.
