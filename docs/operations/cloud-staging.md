# Guarded Vercel and Render staging

Issue #43 uses Vercel for the independent landing preview and Render for the authenticated synthetic pilot. Keep local HTTPS staging as the first acceptance target.

## Release gate

The manual Vercel workflow runs from the reviewed current main SHA. The GitHub `staging` environment must exist with named reviewers, prevention of self-review, no bypass and main-only deployment policy. An automatically created, unprotected environment or failed metadata read blocks the job. Confirm the latest required main-push CI before submitting a deployment. Use the GitHub environment for provider configuration and secrets.

## Vercel landing preview

Use an existing dedicated, unlinked static project with Vercel Authentication enabled for previews. Keep framework, root, install, build and output overrides unset. No project secrets, bypass links, custom domains or automatic Git deployments are needed. Review the workspace's access and billing before approval.

Set `VERCEL_TEAM_ID` and `VERCEL_PROJECT_ID` as staging variables and `VERCEL_TOKEN` as a staging secret scoped to that workspace. Dispatch **Guarded synthetic staging deployment** on the reviewed current main SHA. The workflow performs a locked build and tests with pinned Node, hashes the ZIP, validates its static paths, and submits its file bytes with the reviewed `vercel.json`. It records the returned deployment ID and verifies the preview's project, source SHA, artifact checksum and anonymous HTTPS denial before reporting `preview_protection_verified`. It does not pass an auth bypass header or publish a production alias. An authorized reviewer must open the URL with their Vercel login for a visual acceptance check. Keep the previous approved preview URL for rollback.

The seven-day GitHub artifact preserves the checksum and sanitized deployment metadata. If a POST times out, inspect the existing deploy history before retrying. Provider responses and tokens are excluded from retained evidence. [Vercel deployment API](https://vercel.com/docs/rest-api/deployments/create-a-new-deployment) · [Vercel Authentication](https://vercel.com/docs/deployment-protection/methods-to-protect-deployments/vercel-authentication)

## Render authenticated staging

`Dockerfile.render` assembles the same verified API, Caddy and web builds used for local acceptance. It runs Caddy and ASP.NET as the API image's non-root user. Caddy binds Render's service port and keeps the API at `127.0.0.1:8080`, overwrites forwarded headers and serves the browser SPA and API from one hostname. Bind the exact TLS hostname in `StagingProxy__Host`. Confirm the provider terminates HTTPS and emits the canonical Host on requests and health checks. App login/CSRF and native bearer authentication remain at the API.

```sh
docker build -f infra/cloud/Dockerfile.render \
  --build-arg API_IMAGE="$VERIFIED_API_IMAGE" \
  --build-arg GATEWAY_IMAGE="$VERIFIED_GATEWAY_IMAGE" \
  --build-arg WEB_IMAGE="$VERIFIED_WEB_IMAGE" .
```

Use digest-pinned inputs from the same reviewed source revision. The disabled Blueprint template uses a deliberately invalid digest and an empty ingress allowlist. Provider-side restrictions require an eligible plan. No cloud HTTP service is provisioned by CI. Revalidate the offline template before approving an external target. [Render deploy from an image](https://render.com/docs/deploying-an-image) · [Render inbound restrictions](https://render.com/docs/blueprint-spec#inbound-ip-rules)

Render stays blocked until a human approves the provider, cost and ingress policy, and the release verifies all of the following:

- Actual source SHA, final image digest, service ID, database target identity and prior release are bound to the protected migration and backup/restore evidence.
- PostgreSQL 18 uses the private network with external access disabled. Grant distinct operator migration and least-privilege runtime identities. Store runtime credentials only on the application and keep migration credentials in the approved operations environment.
- The exact Caddy/Render path passes TLS, host checks, proxy header handling, browser cookie/CSRF, bearer logout, readiness and external access restriction tests. No model service or administrative endpoint is published. AI flags are explicitly off.
- Restore any scoped backup to a fresh isolated database before recovery. Use the previous verified image digest for rollback only after confirming schema compatibility. Keep deployment manual.

[Render PostgreSQL access controls](https://render.com/docs/postgresql-creating-connecting#restricting-external-access) · [Render managed TLS](https://render.com/docs/tls) · [Render health checks](https://render.com/docs/health-checks)

## Local verification

```sh
python3 -m unittest discover -s infra/cloud/tests -v
actionlint .github/workflows/staging-deploy.yml
bash -n infra/cloud/start-render.sh
python3 scripts/verify.py --scope bootstrap
```

Local smoke should publish only a disposable loopback port. Start a fresh PostgreSQL database on an isolated Docker network, run the existing migration operator command and start the test image with its runtime connection. Verify canonical-host web and API routes, readiness, denied access and loopback-only API binding. Cloud service, registry, plan and ingress acceptance are separate.
