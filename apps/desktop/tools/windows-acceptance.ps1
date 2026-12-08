#requires -Version 7.0
<#
.SYNOPSIS
  Automated part of the Windows 11 acceptance run: SDK check, verify-windows.ps1, smoke harness at the current display scaling.

.DESCRIPTION
  Run on a licensed Windows 11 machine, signed in interactively:  pwsh apps/desktop/tools/windows-acceptance.ps1
  Run it once per display scaling and contrast theme you want covered: you change the setting, the script only reads it.
  It changes no system setting. Output (screenshots, result.json, acceptance.json) goes to apps\desktop\TestResults\acceptance.
  A pass here is not acceptance: the manual checks in apps/desktop/docs/windows-acceptance-checklist.md are still required.
#>
[CmdletBinding()]
param(
  [int]$SmokeTimeoutSeconds = 600
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Run this on Windows.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path

$wanted = (Get-Content -Raw (Join-Path $root 'global.json') | ConvertFrom-Json).sdk.version
Push-Location $root
try { $found = "$(dotnet --version 2>&1)".Trim() } finally { Pop-Location }
if ($found -ne $wanted) { throw "global.json needs .NET SDK $wanted; 'dotnet --version' says: $found" }

# Process-local only: without DPI awareness Windows reports 96 DPI and scaled screen sizes to this process.
Add-Type -Namespace Goldtech -Name Dpi -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForSystem();
'@
[void][Goldtech.Dpi]::SetProcessDPIAware()
Add-Type -AssemblyName System.Windows.Forms
$scale = [Goldtech.Dpi]::GetDpiForSystem() / 96
$scaleText = $scale.ToString([Globalization.CultureInfo]::InvariantCulture)

$out = Join-Path $root ('apps\desktop\TestResults\acceptance\{0:yyyyMMddTHHmmss}-{1}pct' -f (Get-Date), [int]($scale * 100))
$verify = Join-Path $out 'verify'
$shots = Join-Path $out 'smoke'
New-Item -ItemType Directory -Force -Path $shots | Out-Null

$windows = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$record = [ordered]@{
  osBuild        = "$([Environment]::OSVersion.Version.Build).$($windows.UBR)"
  osRelease      = $windows.DisplayVersion
  sdk            = $found
  displayScale   = $scale
  highContrast   = [System.Windows.Forms.SystemInformation]::HighContrast
  screens        = @([System.Windows.Forms.Screen]::AllScreens | ForEach-Object {
      [ordered]@{ primary = $_.Primary; width = $_.Bounds.Width; height = $_.Bounds.Height; workWidth = $_.WorkingArea.Width; workHeight = $_.WorkingArea.Height }
    })
  screenSizeNote = 'Physical pixels as seen by a system-DPI-aware process; secondary screens with another scale may be approximate.'
  verifyWindows  = 'NOT RUN'
  smokeExitCode  = $null
  notTested      = @()
}

try {
  # Its own smoke step takes a whole-number scale only, so the harness is run below instead.
  & (Join-Path $PSScriptRoot 'verify-windows.ps1') -Root $root -Out $verify -SkipSmoke
  $record.verifyWindows = 'PASS'

  & (Join-Path $verify 'publish\smoke\Goldtech.Desktop.SmokeTests.exe') --demo --out $shots --timeout-seconds $SmokeTimeoutSeconds --expect-scale $scaleText
  $record.smokeExitCode = $LASTEXITCODE
  $result = Join-Path $shots 'result.json'
  if (Test-Path $result) {
    $record.notTested = @((Get-Content -Raw $result | ConvertFrom-Json).checks | Where-Object { $_.name -like 'NOT TESTED*' } | ForEach-Object { $_.name })
  }
}
finally {
  if ($record.verifyWindows -ne 'PASS') { $record.verifyWindows = 'FAIL' }
  $record | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 (Join-Path $shots 'acceptance.json')
}

Write-Host "Evidence: $shots"
if ($record.smokeExitCode -ne 0) { throw "smoke harness failed with exit code $($record.smokeExitCode); see result.json" }
Write-Host "AUTOMATED_ACCEPTANCE=PASS at $($scale * 100)% ($($record.notTested.Count) size(s) NOT TESTED). Manual checklist still open."
