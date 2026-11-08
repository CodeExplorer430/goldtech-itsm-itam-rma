# Guarded cloud staging

Status: configuration and offline guard tests only. No resource creation, billing activation,
provider credentials, deployment, HTTPS acceptance or production authorization is claimed.
This package implements coordination issue #43; the synthetic sprint specification is
`specs/010-staging/spec.md` when integrated by the lead.

Render deployment is deliberately disabled in code pending a reviewed **target-bound** migration
evidence contract. A successful run at the same SHA does not establish which Render service or
database was migrated. Activation requires evidence binding the immutable source SHA, environment,
service ID and non-secret database target identity to reviewed backup/preflight results, plus
consumer verification against the selected protected target. Environment flags cannot bypass
this block. The Render API adapter remains preparatory configuration, not an enabled deploy path.

## Activation contract

The lead owns shared CI; this package owns `infra/cloud`, `staging-deploy.yml` and this runbook.
Claude/Antigravity owns landing UI. Supply an independent locked build at `apps/landing`
with `npm run build` producing `dist/index.html`; authenticated React screens are not landing content.
The absent landing tree deliberately blocks Netlify execution. `netlify.toml` is a reference;
the landing owner must place equivalent security headers in its deployed `_headers` file or
reviewed project configuration. No UI or landing source is generated here.

Before enabling the workflow, a human must configure GitHub environment **staging** with
required reviewers, prevent self-review, disallow protection bypass and permit only `main`.
A YAML environment name does not establish those protections. The release gate reads
`GET /repos/{owner}/{repo}/environments/staging` before CI or provider operations and requires
an existing `required_reviewers` protection rule with nonempty reviewers and
`prevent_self_review=true`. An automatically created unprotected environment, missing metadata,
or denied metadata access blocks deployment even when provider credentials exist. Configure
read access to this metadata for the workflow token; do not bypass the check when unavailable.
This metadata check does not itself create protections or substitute for GitHub enforcing the
job approval. Disable provider Git auto-deploys.
Set environment secrets and variables; never commit `.env`, credentials or provider API responses.

| Target | Environment variables | Environment secrets |
|---|---|---|
| Netlify | `NETLIFY_SITE_ID` (existing UUID), `NETLIFY_STAGING_ORIGIN` (exact HTTPS origin) | `NETLIFY_AUTH_TOKEN` |
| Render | `RENDER_SERVICE_ID`, `RENDER_STAGING_ORIGIN`, `SYNTHETIC_PREVIEW_APPROVED=true` | `RENDER_API_KEY` |

Render must be an existing Docker web service attached to this repository, with `autoDeploy=no`.
Its origin must match the reviewed environment variable. Configure least-privilege runtime DB
credentials separately from operator migration credentials, `AllowedHosts`, trusted provider
proxy handling, bounded logs and synthetic accounts. Review provider proxy topology independently
of local Caddy/ngrok configuration. Bind ASP.NET to Render's service port using reviewed service
configuration; the local Docker image exposes 8080. The workflow does not provision a database,
modify service settings or infer secure forwarding trust from an HTTPS URL.

Set service overrides `Ai__Enabled=false`, `Ai__AllowExternalSynthetic=false` and
`Ai__SyntheticDataOnly=false`. All three are checked before deployment. The API kill switch
must be included in the composed source revision. No remote model keys belong in this service.
Service-level overrides are required because Render's env-vars API omits linked environment-group
variables; effective runtime behavior still requires acceptance tests.

## Run and evidence

1. Merge reviewed changes through protected rules. Wait for successful `bootstrap.yml` and
   `dotnet.yml` **push** runs at the exact main SHA and successful current-source check runs.
   Composite-only success, skipped checks, pending checks and older revisions are rejected.
2. For Render, the operator must first run the separately reviewed
   `.github/workflows/staging-migrate.yml` at that same SHA. It must use `workflow_dispatch`,
   protected approval, a disposable synthetic target, a verified backup/restore result and
   migration/schema preflight. Pass its successful run ID to deployment.
   **That migration workflow is absent in this package: actual Render deployment is BLOCKED**
   until it exists and has genuine evidence. Never substitute a CI test run or invent a run ID.
3. Manually dispatch **Guarded synthetic staging deployment** from main with `source_sha`
   equal to the dispatch SHA and current main; choose `netlify` or `render`. Reviewers must
   inspect source, provider target, migration evidence and synthetic-data constraints.
4. The workflow builds a locked landing ZIP or snapshots Render source with `git archive`.
   SHA-256 is checked immediately before provider invocation. Netlify receives those exact ZIP
   bytes through its official API. Render receives the exact source commit through its official
   API and rebuilds remotely: its source archive checksum is **not a deployed binary checksum**.
5. Provider readiness is polled for at most five minutes plus bounded HTTP request timeouts.
   Redirects are rejected, HTTPS certificates use platform validation, and readiness failures
   fail the job. Render smoke checks liveness, DB/schema readiness and unauthorized ticket access
   returning 401. Netlify additionally requires the site’s `published_deploy.id` to equal the new deployment ID
   before smoke checks the configured HTTPS origin; serving an older site cannot pass.
6. Download the seven-day artifact containing checksums and `deployment-provenance.json`.
   It records source SHA, provider deployment ID, previous deployment ID, run ID and smoke state.
   A started or failed deployment is not acceptance. Provider bodies, tokens and narratives are
   deliberately omitted. The Python helper sends no automatic retries of deployment POSTs.

Full browser cookie/CSRF, native login/logout, asset/RMA and Windows/Android acceptance remain
separate sprint gates. This smoke suite does not prove those flows. Review provenance even after
a failed job; a provider may have accepted a request before a timeout. Inspect that deployment
before retrying rather than creating duplicate deployments.

Local verification (no provider credentials or paid resources required):

```text
python3 -m unittest discover -s infra/cloud/tests -v
actionlint .github/workflows/staging-deploy.yml
python3 scripts/verify.py --scope bootstrap
```

## Rollback and bounded teardown

Stop further dispatches and retain the failed run/deployment IDs. A human checks whether schema
changes are backward compatible before restoring an application revision. Netlify can republish
the recorded previous deployment using its restore endpoint. Render can redeploy the recorded
previous approved source revision through its dashboard/API with auto-deploy still disabled.
The forward-deploy workflow intentionally accepts current main only; it is not a rollback bypass.
Verify HTTPS and synthetic acceptance after rollback. Restore a verified backup to a disposable
replacement DB when needed; destructive Down migrations are not a recovery strategy.

No automatic deletion or resource creation is implemented. Stop only the named preview service
through provider controls after preserving evidence. Never delete an unrelated service or enable
billing. No Goldtech records may enter Render Free, temporary or expiring databases.

## Alternatives and feasibility

| Provider | Suitable capability | Constraint / decision |
|---|---|---|
| Netlify | Independent static academic landing | Existing approved project only; no API credentials in browser assets |
| Render | Disposable ASP.NET Docker preview | Synthetic data only; separately reviewed database/migration and proxy configuration |
| Vercel | Alternative static showcase | Hobby is personal noncommercial only; no blanket Goldtech business eligibility |
| Railway | Container API/DB evaluation | Subscription/resource pricing and trial limits; no assumed permanent free staging |
| Fly.io | Container API evaluation | Trial is bounded; continued use can require payment method; no billing activation |
| Azure Container Apps | Container API with managed identity options | Consumption includes billable compute/requests beyond grants; requires separately approved subscription/network/DB design |

Official sources checked 2026-11-08:
[GitHub environment API](https://docs.github.com/en/rest/deployments/environments#get-an-environment),
[Netlify ZIP API](https://docs.netlify.com/api-and-cli-guides/api-guides/get-started-with-api/),
[Netlify OpenAPI](https://open-api.netlify.com/),
[Render deploy API](https://api-docs.render.com/reference/create-deploy),
[Render service API](https://api-docs.render.com/reference/retrieve-service),
[Render environment API](https://api-docs.render.com/reference/get-env-vars-for-service),
[Vercel Hobby](https://vercel.com/docs/plans/hobby),
[Railway plans](https://docs.railway.com/pricing/plans),
[Fly trial](https://fly.io/docs/about/free-trial/),
[Azure billing](https://learn.microsoft.com/azure/container-apps/billing).
Provider-specific APIs avoid adding CLI dependencies. Revalidate schema and eligibility before
activation; never label deployment complete without credentials and observed deployment evidence.

Implementation verification on branch `feat/staging-cloud` (2026-11-08): eleven focused Python
unit tests passed; actionlint returned exit 0; bootstrap returned PASS; `git diff --check`
returned exit 0. Gitleaks scans of `infra/cloud`, workflows and operations docs found no leaks.
The repository-root Python unittest discovery found zero tests and is not backend verification.
No provider request with credentials, deployment, cloud migration, browser/device test or paid
resource action was performed. Runtime/provider schema acceptance remains blocked on activation.

The review-only `infra/cloud/render.yaml` blueprint pins the API build path, disables auto-deploy and all inference, and leaves database/host/proxy settings in the secret store. It does not provision a database or authorize applying the blueprint. Render proxy trust addresses must be observed and reviewed; arbitrary forwarded-header trust is prohibited. The deployment helper intentionally refuses Render until a target-bound migration contract exists. Syntax reference: [Render Blueprint specification](https://render.com/docs/blueprint-spec).
