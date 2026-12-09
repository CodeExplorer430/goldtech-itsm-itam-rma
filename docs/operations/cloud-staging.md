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
