# Guarded Vercel and Render staging

Issue #43 uses Vercel for the independent landing preview and Render for the authenticated synthetic pilot. Keep local HTTPS staging as the first acceptance target.

## Release gate

The manual Vercel workflow runs from the reviewed current main SHA. The GitHub `staging` environment must exist with named reviewers, prevention of self-review, no bypass and main-only deployment policy. An automatically created, unprotected environment or failed metadata read blocks the job. Confirm the latest required main-push CI before submitting a deployment. Use the GitHub environment for provider configuration and secrets.

## Vercel landing preview

Use an existing dedicated, unlinked static project with Vercel Authentication enabled for previews. Keep framework, root, install, build and output overrides unset. No project secrets, bypass links, custom domains or automatic Git deployments are needed. Review the workspace's access and billing before approval.

Set `VERCEL_TEAM_ID` and `VERCEL_PROJECT_ID` as staging variables and `VERCEL_TOKEN` as a staging secret scoped to that workspace. Dispatch **Guarded synthetic staging deployment** on the reviewed current main SHA. The workflow performs a locked build and tests with pinned Node, hashes the ZIP, validates its static paths, and submits its file bytes with the reviewed `vercel.json`. It records the returned deployment ID and verifies the preview's project, source SHA, artifact checksum and anonymous HTTPS denial before reporting `preview_protection_verified`. It does not pass an auth bypass header or publish a production alias. An authorized reviewer must open the URL with their Vercel login for a visual acceptance check. Keep the previous approved preview URL for rollback.

The seven-day GitHub artifact preserves the checksum and sanitized deployment metadata. If a POST times out, inspect the existing deploy history before retrying. Provider responses and tokens are excluded from retained evidence. [Vercel deployment API](https://vercel.com/docs/rest-api/deployments/create-a-new-deployment) · [Vercel Authentication](https://vercel.com/docs/deployment-protection/methods-to-protect-deployments/vercel-authentication)

## Render authenticated staging

The candidate cloud image serves the built React portal and API from ASP.NET Core on the same origin. It copies the web image's static files and runs as the non-root API image user. It binds the Render service port and serves API errors and health routes without SPA fallback. The cloud configuration disables OpenAPI publication and the Kestrel server header, applies a 1 MiB body limit, and emits `nosniff`, `no-referrer`, and `no-store`.

```sh
docker build -f infra/cloud/Dockerfile.render \
  --build-arg API_IMAGE="$VERIFIED_API_IMAGE" \
  --build-arg WEB_IMAGE="$VERIFIED_WEB_IMAGE" .
```

Supply digest-pinned API and web inputs from one reviewed source revision. The disabled Blueprint retains its placeholder digest and ingress gate. Local Compose retains its existing gateway.

Set `RenderIngress__Host` to the exact public DNS name. The app checks the original Host and, outside health routes, requires one exact `X-Forwarded-Proto: https` value. It uses that value only to set the request scheme and strips forwarding headers before application code runs. Verify on Render that the edge overwrites the scheme header, preserves the expected Host, enforces public HTTPS, and prevents direct origin access. See [Public Render ingress](../security/render-ingress.md).

Login uses a shared limit of 30 attempts per minute plus account lockout. Behind Render, `/health/ready` probes are coalesced via a short single-flight cache (10 s ready / 3 s failure) and shared route-class limits cap health (`60/min`), portal/static (`120/min`), and non-login `/api/*` (`240/min`) requests regardless of spoofed auth headers. Because Render Free provides no trusted per-visitor IP filtering, public deployment remains gated pending review and owner acceptance of shared-bucket DoS exposure and verification of Render edge behavior.

Render Free services are publicly reachable by default and cannot use service-level inbound IP restrictions; only Scale and Enterprise offer those rules for web services. This review-only Blueprint therefore does not set `ipAllowList` and must not be described as network-restricted. Keep it undeployed until a human approves the public-service authentication and provider-ingress policy. See [Render inbound IP rules](https://render.com/docs/inbound-ip-rules) and [Free services](https://render.com/docs/free).

Render stays blocked until a human approves the provider, cost and ingress policy, and the release verifies all of the following:

- Actual source SHA, final image digest, service ID, database target identity and prior release are bound to the protected migration and backup/restore evidence.
- Neon PostgreSQL 18 uses a verified TLS connection to the approved synthetic branch. Use an exact server hostname and certificate validation, require channel binding on the verified paths, and grant distinct migration and least-privilege runtime identities. Keep runtime credentials on the application and migration credentials in the approved operations environment. Measure cold and warm readiness and the impact of provider probes on Neon compute usage before release.
- The exact Render ingress path passes TLS, host checks, proxy header handling, browser cookie/CSRF, bearer logout, readiness and external access restriction tests. Only the API and portal listener is published. No model service or administrative endpoint is published. AI flags are explicitly off.
- Restore any scoped backup to a fresh isolated database before recovery. Use the previous verified image digest for rollback only after confirming schema compatibility. Keep deployment manual.

[Render PostgreSQL access controls](https://render.com/docs/postgresql-creating-connecting#restricting-external-access) · [Render managed TLS](https://render.com/docs/tls) · [Render health checks](https://render.com/docs/health-checks)

## Local verification

```sh
python3 -m unittest discover -s infra/cloud/tests -v
actionlint .github/workflows/staging-deploy.yml
bash -n infra/cloud/start-render.sh
python3 scripts/verify.py --scope bootstrap
```

Local smoke should publish only a disposable loopback port. Start a fresh PostgreSQL database on an isolated Docker network, run the existing migration operator command and start the test image with its runtime connection. Verify canonical-host web and API routes, readiness, denied access and loopback publication. Send the canonical Host and HTTPS scheme marker in the loopback smoke test. Check that wrong hosts and missing or malformed scheme markers are rejected. Verify actual forwarding separately on Render. Cloud service, registry, plan and ingress acceptance are separate.

## Durable workstation release

**Populated staging safety:** This lane targets an older synthetic staging environment and assumes an empty database before initializing identities and running its seed. Do not run it unchanged against the current populated portal database. First review an incremental release path bound to the actual service and database, with a restored backup, a disposable populated-branch rehearsal and verified runtime grants. Do not run initialization, seed, or a destructive schema downgrade on the populated target. Rolling back to an API image that ignores diagnosis-verification provenance can allow unverified historical outcomes to resolve tickets; use a reviewed compatible image or suspend service until recovery is verified.


Issue #43 authorizes the reviewed local operator lane. Use its exact merged commit and fresh disposable workflow dispatch. Build from a clean checkout and publish a single linux/amd64 manifest to `ghcr.io/codeexplorer430/goldtech-staging`. Use same-source API and portal inputs with `Dockerfile.render`, set the OCI revision label to the merged commit, and compare the pushed digest with the image config ID captured from the build. Sign in to Docker with the approved package credential. Keep the registry private and use a Render registry credential with pull-only access.

Use one mode 0700 workstation state root outside the repository, a mode 0700 release subdirectory, and a separately stored 32-byte key in a mode 0600 file. Supply `GH_TOKEN`, `GHCR_USERNAME`, `GHCR_TOKEN`, `RENDER_API_KEY`, and the approved `GOLDTECH_RENDER_WORKSPACE` via local credential storage. Resolve Neon credentials through the authenticated local CLI. Never put credentials on a command line. Create an expiring `goldtech-release-qa-*` child of `br-cold-surf-bi7vni8w` while the durable child is empty. Record its branch ID.

Run `python3 -m infra.cloud.operator_release` with the following subcommands. Supply `--state-root`, `--release`, and `--key` throughout. Supply `--sha`, `--image`, `--built-config` (the image config ID recorded before push), and `--rehearsal-run` for every step except rollback.

1. **`qa --qa-branch … --registry-credential …`** creates or resolves the Free Singapore service, runs current scans, verifies HTTPS and access control against a separate QA database, and exercises suspension before resuming QA. Confirm the absence of direct ingress in the provider workspace and review the dependency and image findings with Antigravity.
2. **`migrate --approval-comment …`** applies migrations, verifies least privilege, seed idempotence and actual backup restoration, then writes authenticated durable evidence. The approval comment is the project-owner release sign-off on issue #43 after technical review. Its plain-text lines must include `Goldtech durable synthetic staging approved`, the source SHA, full pinned image, exact Neon target, workspace ID, service ID, QA deploy ID, and each scan report SHA-256.
3. **`verify --approval-comment …`** independently validates evidence and live state. **`deploy --approval-comment …`** repeats the checks, injects the durable runtime secret through Render, deploys and verifies the final origin. A new source requires new evidence and review. Keep the release directory, archives, and recovery material.
4. **`rollback`** suspends the bound service even if main has advanced. If database recovery is necessary, restore the encrypted archive into a fresh isolated target, verify its content and role grants, and review the target before any cutover. Never replace the durable database in place.

On a provider timeout, inspect the recorded operation and Render deploy inventory. The operator reconciles an observed deployment and stops on an unresolved request. Preserve the existing release directory while investigating. Keep QA and durable credentials separate. Use the issue for sanitized digests and outcome only.

## Populated Staging Cutover, Recovery & Retention Hardening (2026-12-13)

- **Two-Stage Barrier Cutover (`F-01`, `F-09`, `F-13`):** Keep `goldtech_runtime` locked (`NOLOGIN`) across database migration AND the initial `closed` Render deployment of the candidate digest (`GET /health/ready` returns `200 {"status":"maintenance_bootstrap"}` without database access while API routes return `503` pre-auth). Only after verifying the candidate image digest is live under `closed` maintenance does the operator unlock `goldtech_runtime` and deploy the `canary` window. Persist immutable deployment commitments before mutating Render configuration, and revalidate `main`, unedited Issue `#43` approval (`F-35`), image provenance, and advisory lock liveness (`F-32`) before each dangerous transition.
- **Authenticated Canary & Post-Cutover Recovery (`F-07`, `F-08`, `F-42`):** CLI `verify` fails closed without an authenticated HTTP canary probe covering reads, canary writes, non-canary denials, and unexpired `Commands` preservation (`F-42`). Post-cutover recovery uses distinct `recovery-attempt-<id>` ledger phases with fresh bounded barrier windows and rejects unsupported `forward-fix` invocations prior to engaging the barrier.
- **Backup Key Separation & Migration Cleanup (`F-12`, `F-31`, `F-40`):** Store the 32-byte recovery key strictly outside the backup/ledger directory (`0600`, validated after symlink resolution) and invoke GPG with an ephemeral `0700` `--homedir`, `--no-symkey-cache`, and `--passphrase-fd`. Run EF migrations in uniquely named, labeled containers cleaned up in `finally` with targeted migration-session termination.
- **Expired Session & Command Retention (`F-17`):** `ExpiredRecordCleanupService` deletes expired `Sessions` and `Commands` rows in bounded batches using `IX_Sessions_ExpiresAt` and `IX_Commands_ExpiresAt` and pauses automatically while maintenance barriers are engaged. On Render Free, periodic timers pause when the container idles to zero and catch up automatically on startup.

## v1.3.0-staging Populated Cutover, Incident & Recovery Record (`rel-bc40f70`)

Release `v1.3.0-staging` (`rel-bc40f70`) upgraded the populated academic staging environment from exact protected-main source `bc40f700a2dd385a19ea1842fbbae0e2b912a901` using immutable image `ghcr.io/codeexplorer430/goldtech-staging@sha256:9d2fa86706887ee9c37ccc55b9b871ff595c5253eec29263826500b6b7d029e6` under owner Issue `#43` authorization comment `7736571872`.

1. **Backup & Additive Migration:** Pre-migration encrypted backup completed (`archive_sha256=f95e645847fd27d33b053aaf48d1cc6d3daaf1698fee3f2301910a61bb5bf125`) with isolated PostgreSQL 18 restore, role/ACL reconstruction, and post-restore credential/session invalidation verified (`restore_verified=true`, `roles_restored=true`, `ownership_and_acls_restored=true`, `post_restore_invalidation_verified=true`). Migration applied only `20261214000000_AccountAdministrationAndRecovery` (`10/10` migrations), verified 22-table `goldtech_runtime` privileges and all three protective triggers (`trg_guard_account_admin_membership`, `trg_guard_protected_users`, `trg_guard_protected_account_credentials`), and preserved all existing records (`preserved=true`).
2. **Initial Deployment Timeout:** During `deploy`, Stage 1 `closed` (`dep-dcgknnl9fdbs73btmus0`, replacing `v1.2.0-staging` `dep-dcfpqf6tlv9c73edhkk0`) and Stage 2 `canary` (`dep-dcgkraegekts73fbfalg`) completed before the operator process hit an `1800`-second subprocess timeout during ISP-induced Render API TLS retries.
3. **Maintenance Barrier Expiry & Fail-Closed HTTP 503:** The first recovery attempt (`r1-0fda4a28`) encountered the original maintenance barrier expiry (`2026-12-15T14:46:01Z`), observed live fail-closed `HTTP 503` enforcement (`14:56:36Z`), and cleanly re-engaged containment (`goldtech_runtime` set `NOLOGIN`, Render service suspended) without weakening the barrier or running any down-migration.
4. **Reviewed Compatible-Image Recovery & Traffic Release:** The second recovery attempt (`r2-6c066f87`, mode `compatible-image`, fresh 60-minute barrier window, `used_down_migration=false`, `preserves_post_cutover_records=true`) executed Stage 1 `closed` (`dep-dcglh3cipgvc73816hsg`), Stage 2 `canary` (`dep-dcgljbegekts73fdo280`) with authenticated canary probes and 22-table preservation pass, and Stage 3 normal-traffic release (`dep-dcglrg6c6qcc73fble40`, zero `MaintenanceBarrier__*` environment variables, `Ai__Enabled=false`).
5. **Post-Cutover Verification & Distribution:** Under subsequent owner approval, one initial fictional `AccountAdmin` (`acct-admin-01@goldtech.example`, protected and enabled, roles `AccountAdmin,Requester`) was provisioned via the reviewed operator-only CLI with credentials stored strictly outside the repository (`0600`), preserving all original synthetic records (`37` users total, `60` tickets, `45` assets, `18` RMA cases). Exact-source `bc40f70` Windows (`unsigned`) and Android (`test-signed`) evaluation packages were published under immutable `releases/v1.3.0-staging/` paths without altering `v1.1.1-staging` or `v1.2.0-staging`.
