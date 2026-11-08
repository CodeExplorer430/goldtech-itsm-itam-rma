#Requires -Version 7.4
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [ValidateSet('Validate','Start','Stop','Health','Logs','Backup','Restore','Reset')]
    [string]$Action = 'Validate',
    [string]$EnvironmentFile,
    [string[]]$ComposeFile = @(),
    [string]$BackupPath,
    [string]$RestorePath,
    [string]$RecoveryPath,
    [ValidateRange(10,900)][int]$TimeoutSeconds = 120,
    [ValidateRange(1,200)][int]$Tail = 30
)
$ErrorActionPreference = 'Stop'

function Invoke-BoundedProcess {
    param(
        [string]$Executable, [string[]]$Arguments,
        [ValidateRange(1,900)][int]$TimeoutSeconds = 120,
        [string]$InputFile, [string]$OutputFile
    )
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardInput = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    $inputStream = $outputStream = $stdin = $null
    $createdOutput = $false
    $succeeded = $false
    $started = $false
    try {
        if ($InputFile) { $inputStream = [IO.File]::OpenRead($InputFile) }
        if ($OutputFile) {
            $options = [IO.FileStreamOptions]::new()
            $options.Mode = [IO.FileMode]::CreateNew
            $options.Access = [IO.FileAccess]::Write
            $options.Share = [IO.FileShare]::None
            if (-not $IsWindows) { $options.UnixCreateMode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite }
            $outputStream = [IO.FileStream]::new($OutputFile, $options)
            $createdOutput = $true
        }
        if (-not $process.Start()) { throw 'Process could not start.' }
        $started = $true
        $stderr = $process.StandardError.ReadToEndAsync()
        if ($outputStream) { $stdout = $process.StandardOutput.BaseStream.CopyToAsync($outputStream) }
        else { $stdout = $process.StandardOutput.ReadToEndAsync() }
        if ($inputStream) { $stdin = $inputStream.CopyToAsync($process.StandardInput.BaseStream) }
        else { $process.StandardInput.Close() }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while ($true) {
            if ($inputStream -and $stdin.IsCompleted) {
                $stdin.GetAwaiter().GetResult()
                $process.StandardInput.Close()
                $inputStream.Dispose()
                $inputStream = $null
            }
            if ($process.HasExited -and $stdout.IsCompleted -and $stderr.IsCompleted -and (-not $inputStream -or $stdin.IsCompleted)) { break }
            if ($timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw 'Process timed out; any still-running parent process tree was terminated.' }
            Start-Sleep -Milliseconds 100
        }
        if ($process.ExitCode -ne 0) { throw "Process failed with exit code $($process.ExitCode); raw diagnostics suppressed to protect credentials." }
        if ($stdin) { $stdin.GetAwaiter().GetResult() }
        $result = $stdout.GetAwaiter().GetResult()
        $null = $stderr.GetAwaiter().GetResult()
        $succeeded = $true
        if (-not $OutputFile) { return $result }
    } finally {
        if ($started -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit(5000) | Out-Null }
        if ($inputStream) { $inputStream.Dispose() }
        if ($outputStream) { $outputStream.Dispose() }
        $process.Dispose()
        if ($createdOutput -and -not $succeeded) { [IO.File]::Delete($OutputFile) }
    }
}

function Get-StagingDockerExecutable {
    return (Get-Command docker -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}

function New-StagingComposeArguments {
    param([string]$EnvironmentFile, [string[]]$ComposeFile = @())
    if (-not $ComposeFile.Count) { $ComposeFile = @(Join-Path $PSScriptRoot '../../infra/staging/compose.yaml') }
    $arguments = @('compose','--project-name','goldtech-staging','--env-file',(Resolve-Path -LiteralPath $EnvironmentFile).Path)
    foreach ($file in $ComposeFile) {
        $arguments += @('--file',(Resolve-Path -LiteralPath $file).Path)
    }
    return $arguments
}

function Invoke-StagingCompose {
    param([string[]]$Arguments, [string]$InputFile, [string]$OutputFile)
    Invoke-BoundedProcess $script:Docker ($script:ComposeArguments + $Arguments) -TimeoutSeconds $TimeoutSeconds -InputFile $InputFile -OutputFile $OutputFile
}

function Test-StagingArchive([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf) -or (Get-Item -LiteralPath $Path).Length -eq 0) {
        throw 'Backup archive is missing or empty.'
    }
    Invoke-StagingCompose @('exec','-T','postgres','pg_restore','--list') -InputFile $Path | Out-Null
}

function Backup-StagingDatabase([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'Supply a new backup path outside the repository.' }
    $destination = [IO.Path]::GetFullPath($Path)
    $root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')) + [IO.Path]::DirectorySeparatorChar
    if ($destination.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw 'Keep database archives outside the repository.' }
    if (Test-Path -LiteralPath $destination) { throw 'Backup destination already exists; refusing overwrite.' }
    $partial = "$destination.partial"
    $createdPartial = $false
    try {
        Invoke-StagingCompose @('exec','-T','postgres','sh','-c','exec pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --format=custom') -OutputFile $partial | Out-Null
        $createdPartial = $true
        Test-StagingArchive $partial
        [IO.File]::Move($partial, $destination, $false)
        $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
        Write-Output "Backup validated (archive listing); SHA256 $hash"
    } finally {
        # Only remove the partial file created by this operation, never an existing archive.
        if ($createdPartial -and (Test-Path -LiteralPath $partial)) { Remove-Item -LiteralPath $partial }
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }
try {
    if ([string]::IsNullOrWhiteSpace($EnvironmentFile)) { throw 'Supply -EnvironmentFile explicitly.' }
    $script:ComposeArguments = @(New-StagingComposeArguments -EnvironmentFile $EnvironmentFile -ComposeFile $ComposeFile)
    $script:Docker = Get-StagingDockerExecutable
    Invoke-StagingCompose @('config','--quiet') | Out-Null
    switch ($Action) {
        Validate { 'PASS staging Compose configuration.' }
        Start {
            if ($PSCmdlet.ShouldProcess('goldtech-staging', 'Start reviewed staging services; migration remains an explicit operator job')) {
                Invoke-StagingCompose @('up','--detach','--wait','--wait-timeout',"$TimeoutSeconds") | Out-Null
                'Staging services started and Compose health checks passed.'
            }
        }
        Stop {
            if ($PSCmdlet.ShouldProcess('goldtech-staging', 'Stop containers; retain all named volumes')) {
                Invoke-StagingCompose @('stop','--timeout','20') | Out-Null
                'Staging stopped; volumes retained.'
            }
        }
        Health { Invoke-StagingCompose @('ps','--all','--format','json') }
        Logs {
            # Body and credential redaction belongs to service logging; this view suppresses arbitrary application messages.
            $logs = Invoke-StagingCompose @('logs','--no-color','--tail',"$Tail")
            $counts = @{}
            foreach ($line in ($logs -split "`n")) {
                if ($line -match '^([a-zA-Z0-9_.-]+)\s*\|') {
                    $service = $Matches[1]
                    $counts[$service] = 1 + $counts[$service]
                }
            }
            $counts.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name): $($_.Value) recent log lines (content suppressed)" }
        }
        Backup {
            if ($PSCmdlet.ShouldProcess('goldtech-staging postgres', 'Create and validate synthetic database archive')) { Backup-StagingDatabase $BackupPath }
        }
        Restore {
            Test-StagingArchive $RestorePath
            if ($PSCmdlet.ShouldProcess('goldtech-staging database', 'Back up current database, stop traffic, and replace database contents from archive')) {
                Invoke-StagingCompose @('stop','--timeout','20','gateway','api','migrate','provision') | Out-Null
                Backup-StagingDatabase $RecoveryPath
                Invoke-StagingCompose @('exec','-T','postgres','sh','-c','exec pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --single-transaction --exit-on-error') -InputFile $RestorePath | Out-Null
                'Restore complete; application remains stopped. Validate migrations and privileges before Start.'
            }
        }
        Reset {
            if ($PSCmdlet.ShouldProcess('goldtech-staging_pgdata', 'Back up database, remove staging containers and delete only the staging database volume')) {
                $volume = Invoke-BoundedProcess $script:Docker @('volume','inspect','goldtech-staging_pgdata','--format','{{ index .Labels "com.docker.compose.project" }}') -TimeoutSeconds $TimeoutSeconds
                if ($volume.Trim() -ne 'goldtech-staging') { throw 'Database volume ownership mismatch; refusing reset.' }
                Invoke-StagingCompose @('stop','--timeout','20','gateway','api','migrate','provision') | Out-Null
                Backup-StagingDatabase $BackupPath
                Invoke-StagingCompose @('down','--timeout','20') | Out-Null
                Invoke-BoundedProcess $script:Docker @('volume','rm','goldtech-staging_pgdata') -TimeoutSeconds $TimeoutSeconds | Out-Null
                'Staging database reset; backup and other named volumes retained.'
            }
        }
    }
} catch {
    Write-Error $_.Exception.Message
    exit 1
}
