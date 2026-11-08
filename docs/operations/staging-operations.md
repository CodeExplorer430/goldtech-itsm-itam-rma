# PowerShell staging operations

This tool manages synthetic academic staging only. It never changes global Docker, ngrok, firewall or Wine configuration. Run it with PowerShell 7.4 or later on Ubuntu or Windows and Docker Compose v2. The fixed Compose project is `goldtech-staging`; the reviewed composition is `infra/staging/compose.yaml`. Supply an explicit, operator-owned environment file outside the repository. Never put actual credentials on the command line or commit environment files/backups.

The user-approved infrastructure sprint supplies the implementation scope. Authentication, infrastructure and schema changes still require human review before merge. These operations do not establish deployment approval or cross-platform acceptance.

## Bootstrap and validate

Windows PowerShell 5.1 can locate and launch PowerShell 7 without Bash, WSL or an execution-policy change:

```powershell
# Run in Windows PowerShell 5.1. Install PowerShell 7 from the approved
# Microsoft installer first if this check fails; no installer runs here.
$pwsh = Get-Command pwsh.exe -ErrorAction Stop
& $pwsh.Source -NoProfile -File .\scripts\windows\Staging.ps1 `
    -Action Validate -EnvironmentFile C:\StagingSecrets\staging.env
if ($LASTEXITCODE -ne 0) { throw 'Staging validation failed.' }
```

The operational script itself requires PowerShell 7.4 or later. Example paths below are operator-chosen placeholders; select private local directories and restrictive Windows ACLs. On Unix, archive creation uses owner read/write permissions. Backups contain synthetic identities and session hashes: still treat them as secrets.

```powershell
$envFile = 'C:\StagingSecrets\staging.env'
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Validate -EnvironmentFile $envFile
```

For local TLS, pass the base file followed by its override in a PowerShell array:

```powershell
$composeFiles = @('infra/staging/compose.yaml', 'infra/staging/compose.local-tls.yaml')
./scripts/windows/Staging.ps1 -Action Validate -EnvironmentFile $envFile -ComposeFile $composeFiles
./scripts/windows/Staging.ps1 -Action Start -EnvironmentFile $envFile -ComposeFile $composeFiles -Confirm:$false
```

Supply the same ordered `-ComposeFile` array to **every** subsequent health, logs, backup, restore, reset and stop invocation for that stack. Relative paths resolve from the working directory. Omit this parameter only for the default base composition; missing files fail before Docker starts. It does not change TLS certificates, trust stores or ngrok configuration.

Validation uses `docker compose config --quiet`; it does not print resolved secrets. No Docker daemon credentials are inspected. Missing files, failed commands and timeouts return exit code 1. Raw native diagnostics are suppressed because they may contain credentials.

## Start, health and stop

Run the separately reviewed migration and synthetic provisioning jobs according to the staging runbook before serving application traffic. `Start` never silently runs those operator jobs or deletes data. Builds and image resolution belong to the reviewed staging preparation steps; `Start` uses the prepared images and Compose health checks.

```powershell
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Start -EnvironmentFile $envFile -Confirm:$false
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Health -EnvironmentFile $envFile
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Logs -EnvironmentFile $envFile -Tail 30
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Stop -EnvironmentFile $envFile -Confirm:$false
```

Health emits container state JSON; it is not an external HTTPS or authenticated application smoke test. Logs reports bounded recent line counts per container and suppresses arbitrary message bodies. Inspect detailed service logs only in the restricted operator environment after confirming the service logging policy removes credentials, request narratives and sensitive URL paths. Do not paste raw logs into issues or agent prompts.

Stop retains all named volumes. Commands default to a 120-second process deadline (`-TimeoutSeconds 10..900`). The script kills only the process tree it starts on timeout. A timed-out Compose client can leave containers running: inspect `Health` before retrying. Do not run two staging maintenance commands concurrently.

## Backup and recovery

Use a new destination outside the repository each time. Existing files are never overwritten. The script streams `pg_dump` custom-format bytes without PowerShell text conversion, validates with `pg_restore --list`, publishes the archive only after validation and prints its SHA256. Failed partial output is removed; original archives remain untouched. Listing validation proves archive structure, **not** a successful restore or domain consistency: complete the disposable restore test separately.

```powershell
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Backup -EnvironmentFile $envFile `
    -BackupPath C:\StagingBackups\before-change.dump -Confirm:$false
```

The PostgreSQL container must expose `POSTGRES_USER` and `POSTGRES_DB` internally; credentials never become host command arguments. The maintenance account needs dump/restore privileges. Cluster roles/passwords and Data Protection keys are not contained in a single database dump: retain their separate secret/key recovery material and ensure reviewed provisioning recreates runtime roles/grants.

Restore replaces current database contents. It first checks the source archive, stops gateway/API and migration/provision jobs to prevent writes during backup, then creates and validates a new recovery backup. `pg_restore --clean --if-exists --single-transaction --exit-on-error` applies the source in one transaction; failure leaves traffic stopped and returns nonzero. The operator must verify the backup is from this synthetic environment and review schema compatibility before invoking it.

```powershell
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Restore -EnvironmentFile $envFile `
    -RestorePath C:\StagingBackups\known-good.dump `
    -RecoveryPath C:\StagingBackups\before-restore.dump -WhatIf
# Remove -WhatIf only after reviewing the impact; an interactive confirmation follows.
```

After restoration, keep traffic stopped while checking migration state, runtime privileges, audit/history retention and readiness. Start explicitly when those checks pass. Use the new recovery archive to restore the prior state if verification fails; application rollback alone cannot undo schema/data changes.

## Scoped reset

Reset is destructive: it verifies the volume's Compose project label, stops writers, validates a fresh database backup, removes only this project's containers, and deletes only `goldtech-staging_pgdata`. It retains other named volumes (including inference/key storage), unrelated projects and the backup. It refuses ownership mismatches and unavailable/invalid backups. A backup failure after writers stop leaves traffic stopped; diagnose before explicitly restarting. A volume still in use fails removal; do not force deletion.

```powershell
pwsh -NoProfile -File scripts/windows/Staging.ps1 -Action Reset -EnvironmentFile $envFile `
    -BackupPath C:\StagingBackups\before-reset.dump -WhatIf
```

No reset was executed during script verification. After an authorized reset, rerun reviewed initialization/migration/provisioning before Start. Never use Docker prune or `down --volumes` as an alternative.

## Verification

```powershell
pwsh -NoProfile -File tests/operations/Staging.Tests.ps1
```

Tests exercise actual child-process failure/timeout, suppressed diagnostics, binary archive transport, overwrite protection and invalid-backup cleanup using isolated temporary files. They never stop containers or delete Docker volumes. Native Windows execution and the live PostgreSQL backup/restore/reset acceptance loop remain separate required evidence.
