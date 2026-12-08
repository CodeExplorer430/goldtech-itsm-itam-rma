#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../../scripts/windows/Staging.ps1"
function Assert-True($Condition, $Message) { if (-not $Condition) { throw $Message } }
function Assert-Throws([scriptblock]$Code, [string]$Message) {
    try { & $Code } catch { return }
    throw $Message
}
$pwsh = (Get-Command pwsh).Source
$temp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString())
[IO.Directory]::CreateDirectory($temp) | Out-Null
try {
    $dockerPath = & {
        function Get-Command {
            param($Name, $CommandType, $ErrorAction)
            [pscustomobject]@{ Source = '/first/docker' }
            [pscustomobject]@{ Source = '/second/docker' }
        }
        Get-StagingDockerExecutable
    }
    Assert-True ($dockerPath -eq '/first/docker') 'Docker resolution must select exactly one executable when PATH has duplicates.'
    $envFile = Join-Path $temp 'private environment.env'
    $baseFile = Join-Path $temp 'base.yaml'
    $tlsFile = Join-Path $temp 'local tls.yaml'
    foreach ($file in @($envFile,$baseFile,$tlsFile)) { [IO.File]::WriteAllText($file, '') }
    $arguments = @(New-StagingComposeArguments -EnvironmentFile $envFile -ComposeFile @($baseFile,$tlsFile))
    $expected = @('compose','--project-name','goldtech-staging','--env-file',$envFile,'--file',$baseFile,'--file',$tlsFile)
    Assert-True (($arguments -join '|') -eq ($expected -join '|')) 'Compose override order and paths with spaces must be preserved.'
    Assert-Throws { New-StagingComposeArguments -EnvironmentFile $envFile -ComposeFile @($baseFile, (Join-Path $temp 'missing.yaml')) } 'A missing override must fail before Docker runs.'
    $answer = Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '[Console]::Write("ready")') -TimeoutSeconds 10
    Assert-True ($answer -eq 'ready') 'Process output must survive unchanged.'
    Assert-Throws { Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '[Console]::Error.Write("secret-value"); exit 17') -TimeoutSeconds 10 } 'Nonzero process exit must fail.'
    try { Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '[Console]::Error.Write("secret-value"); exit 17') -TimeoutSeconds 10 } catch {
        Assert-True (-not $_.Exception.Message.Contains('secret-value')) 'Native diagnostics must not disclose secrets.'
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Assert-Throws { Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', 'Start-Sleep 30') -TimeoutSeconds 1 } 'Hung process must time out.'
    Assert-True ($timer.Elapsed.TotalSeconds -lt 8) 'Timeout must terminate promptly.'
    $archive = Join-Path $temp 'archive.dump'
    Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '$b=[byte[]](0,10,13,128,255); [Console]::OpenStandardOutput().Write($b)') -OutputFile $archive -TimeoutSeconds 10 | Out-Null
    Assert-True (([IO.File]::ReadAllBytes($archive) -join ',') -eq '0,10,13,128,255') 'Archive output must preserve binary bytes.'
    if (-not $IsWindows) { Assert-True ([IO.File]::GetUnixFileMode($archive) -eq ([IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite)) 'Archive permissions must be private from creation.' }
    $copy = Join-Path $temp 'copy.dump'
    Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '[Console]::OpenStandardInput().CopyTo([Console]::OpenStandardOutput())') -InputFile $archive -OutputFile $copy -TimeoutSeconds 10 | Out-Null
    Assert-True ((Get-FileHash $archive).Hash -eq (Get-FileHash $copy).Hash) 'Archive stdin must preserve binary bytes.'
    Assert-Throws { Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', 'exit 0') -OutputFile $archive } 'Existing archives must never be overwritten.'
    Assert-True (([IO.File]::ReadAllBytes($archive) -join ',') -eq '0,10,13,128,255') 'Rejected overwrite must retain the archive.'
    $partialOutput = Join-Path $temp 'failed-process.dump'
    Assert-Throws { Invoke-BoundedProcess $pwsh @('-NoProfile', '-Command', '[Console]::Write("partial"); exit 12') -OutputFile $partialOutput -TimeoutSeconds 10 } 'Failed archive process must fail.'
    Assert-True (-not (Test-Path $partialOutput)) 'Failed process must remove its own partial output.'
    Assert-Throws { Invoke-BoundedProcess (Join-Path $temp 'missing-executable') @() } 'Missing executable must fail.'
    function Invoke-StagingCompose {
        param([string[]]$Arguments, [string]$InputFile, [string]$OutputFile)
        [IO.File]::WriteAllBytes($OutputFile, [byte[]](1,2,3))
    }
    function Test-StagingArchive([string]$Path) { throw 'invalid synthetic archive' }
    $failedBackup = Join-Path $temp 'invalid.dump'
    Assert-Throws { Backup-StagingDatabase $failedBackup } 'Invalid archive must not become a usable backup.'
    Assert-True (-not (Test-Path $failedBackup)) 'Failed backup must not publish final archive.'
    Assert-True (-not (Test-Path "$failedBackup.partial")) 'Failed validation must remove owned partial archive.'
    $existing = Join-Path $temp 'existing.dump'
    [IO.File]::WriteAllText($existing, 'retain me')
    Assert-Throws { Backup-StagingDatabase $existing } 'Backup must reject existing destination.'
    Assert-True ([IO.File]::ReadAllText($existing) -eq 'retain me') 'Existing backup must be preserved.'
    'PASS staging operations: bounded exits, secret suppression, timeout, binary archives, no overwrite.'
} finally { Remove-Item $temp -Recurse -Force }
