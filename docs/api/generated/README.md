# Frozen runtime integration fixtures

`runtime-fixtures.json` contains actual synthetic authenticated HTTPS request/response exchanges captured from backend source `31f7011fc7b21ba7936b016b35bcc4de29bfa7ac`. Its provenance records the canonical OpenAPI SHA256, generator SHA256 and capture time. The source OpenAPI remains `docs/api/openapi-v1.json`; no second divergent specification is maintained. UUIDs, timestamps, trace identifiers and server-issued asset identifiers are actual disposable test values. They form one internally consistent demonstration, not portable identifiers for another database.

The captures exercise ticket intake/replay, diagnosis-required rejection and resolution, original accepted source retrieval, asset registration/assignment/inspection/component installation and replacement, bounded report data, denied access, stale writes, RMA intake/assessment/release and report reads. AI cases deliberately capture authorization/version failures before inference. No successful model output is fabricated or certified. Login responses and all credentials/session tokens are excluded. The synthetic opaque QR identifier is explicitly redacted in the captured response; provenance lists that field. Other persisted response values are retained. No placeholder is presented as a usable QR value.

Regenerate against an explicitly disposable, operator-owned local HTTPS API with trusted local CA and `_test` database. Build the pinned source, migrate and provision synthetic accounts through the existing operator CLI. Store a temporary ignored, permission-restricted credential file with `{"synthetic":true,"accounts":{"Requester":{"username":"...","password":"..."},"Technician":{...},"Supervisor":{...},"AssetAdmin":{...},"ServiceStaff":{...}}}`. Inject the loopback database connection in `ConnectionStrings__Database`, then run:

```sh
python3 scripts/generate-integration-fixtures.py --base-url https://localhost:17455 --ca .tmp/capture-cert.pem --credentials .tmp/capture-accounts.json
python3 -m unittest discover -s tests/backend-contract -v
```

The generator enforces local HTTPS, validates the disposable database target, compares live and frozen OpenAPI, asserts each expected HTTP status and logs out captured sessions. Remove the temporary credentials after use. Use only synthetic accounts/data; the generator writes real records to its test API.

These captures establish wire behavior, not exhaustive security acceptance. The acceptance packets under `docs/security/acceptance/` preserve historical decisions and the former RMA operation-role replay defect at `383d2df`. This current development source includes the focused PR #27 replay-role fix and PR #34 request-log privacy controls; neither is merged into approved main. The current integration packet records their regression evidence and every unresolved human decision. Neither fixtures nor a green candidate job certifies final merged main or client UI behavior.
