<#
.SYNOPSIS
  Native Windows verification for the WPF desktop client: locked restore, build, unit tests, self-contained publish, automated smoke.

.DESCRIPTION
  PROPOSED for adoption by the CI owner (see apps/desktop/docs/ci-proposal.md); it is not wired into any workflow by the WPF owner.
  Run from any Windows machine with the SDK pinned by global.json:  pwsh apps/desktop/tools/verify-windows.ps1
  Evidence level: automated and non-interactive. A pass proves the app builds, restores from the committed lock files, passes the unit
  tests, publishes self-contained for win-x64 and that the smoke harness drives the real window with synthetic --demo data. It does NOT
  replace a human walkthrough (real keyboard and mouse, 100-150% display scaling, screen reader, high-contrast theme): the status stays
  NATIVE_WINDOWS_UI_UNVERIFIED until someone records that walkthrough.

  Nothing here talks to a backend. Integration tests (Kind=Integration) are excluded and counted separately.
#>
[CmdletBinding()]
param(
  [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path,
  [string]$Out = (Join-Path $Root 'apps\desktop\TestResults\windows'),
  [int]$ExpectScale = 1,
  [int]$SmokeTimeoutSeconds = 180,
  [switch]$SkipSmoke
)

$ErrorActionPreference = 'Stop'
$desktop = Join-Path $Root 'apps\desktop'
$sln = Join-Path $desktop 'Goldtech.Desktop.slnx'
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$results = [ordered]@{}

function Invoke-Step([string]$Name, [scriptblock]$Body) {
  Write-Host "== $Name"
  & $Body
  if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE" }
  $results[$Name] = 'PASS'
}

function Get-TreeHash([string]$Path) {
  $lines = Get-ChildItem -Recurse -File $Path | Sort-Object FullName | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.FullName.Substring($Path.Length).TrimStart('\')
  }
  $lines | Set-Content -Encoding ascii (Join-Path $Out ((Split-Path $Path -Leaf) + '.sha256'))
  $bytes = [Text.Encoding]::ASCII.GetBytes(($lines -join "`n"))
  ([BitConverter]::ToString([Security.Cryptography.SHA256]::HashData($bytes)) -replace '-', '').ToLowerInvariant()
}

Push-Location $Root
try {
  $sha = (git rev-parse HEAD).Trim()
  $dirty = [bool](git status --porcelain)

  # The committed lock files are the contract: no opt-out flag (RestorePackagesWithLockFile=false fails with NU1005 once locks exist).
  Invoke-Step 'restore --locked-mode' { dotnet restore $sln --locked-mode }
  Invoke-Step 'build (Release, warnings are errors via analyzers)' { dotnet build $sln -c Release --no-restore -warnaserror }

  $trx = Join-Path $Out 'unit.trx'
  Invoke-Step 'unit tests (Kind != Integration)' {
    dotnet test (Join-Path $desktop 'Goldtech.Desktop.Core.Tests\Goldtech.Desktop.Core.Tests.csproj') -c Release --no-build `
      --filter 'Kind!=Integration' --logger "trx;LogFileName=$trx" --results-directory $Out
  }
  $counters = (Select-Xml -Path (Join-Path $Out 'unit.trx') -XPath '//ns:Counters' -Namespace @{ ns = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }).Node
  if ([int]$counters.total -lt 1 -or [int]$counters.passed -ne [int]$counters.total) {
    throw "unit tests: expected every executed test to pass, got total=$($counters.total) passed=$($counters.passed) failed=$($counters.failed)"
  }
  $results['unit-total'] = [int]$counters.total

  $pub = Join-Path $Out 'publish'
  $app = Join-Path $pub 'app'
  $smoke = Join-Path $pub 'smoke'
  Invoke-Step 'publish app (win-x64, self-contained)' {
    dotnet publish (Join-Path $desktop 'Goldtech.Desktop\Goldtech.Desktop.csproj') -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o $app
  }
  Invoke-Step 'publish smoke host (win-x64, self-contained)' {
    dotnet publish (Join-Path $desktop 'Goldtech.Desktop.SmokeTests\Goldtech.Desktop.SmokeTests.csproj') -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o $smoke
  }

  # Security floor for the runtime bundled into the self-contained build; raise it with each .NET security release.
  $floor = [version]'10.0.16'
  $bundled = foreach ($config in (Join-Path $app 'Goldtech.Desktop.runtimeconfig.json'), (Join-Path $smoke 'Goldtech.Desktop.SmokeTests.runtimeconfig.json')) {
    $frameworks = (Get-Content -Raw $config | ConvertFrom-Json).runtimeOptions.includedFrameworks
    if (-not $frameworks) { throw "$config bundles no framework" }
    foreach ($f in $frameworks) {
      if ([version]$f.version -lt $floor) { throw "$config bundles $($f.name) $($f.version), below the security floor $floor" }
      "$($f.name) $($f.version)"
    }
  }
  $results['bundled-runtime'] = ($bundled | Sort-Object -Unique) -join ', '

  if (-not $SkipSmoke) {
    $shots = Join-Path $Out 'smoke'
    Invoke-Step 'automated smoke (--demo, synthetic data)' {
      & (Join-Path $smoke 'Goldtech.Desktop.SmokeTests.exe') --demo --out $shots --timeout-seconds $SmokeTimeoutSeconds --expect-scale $ExpectScale
    }
  }

  $provenance = [ordered]@{
    commit        = $sha
    workingTreeDirty = $dirty
    os            = [Environment]::OSVersion.VersionString
    dotnet        = (dotnet --version).Trim()
    appTreeSha256 = Get-TreeHash $app
    smokeTreeSha256 = Get-TreeHash $smoke
    results       = $results
    status        = 'NATIVE_WINDOWS_UI_UNVERIFIED (automated, non-interactive run only)'
  }
  $provenance | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $Out 'windows-provenance.json')
  Write-Host ($provenance | ConvertTo-Json -Depth 4)
  Write-Host 'WINDOWS_VERDICT=PASS (automated; interactive UI acceptance still open)'
}
finally {
  Pop-Location
}
