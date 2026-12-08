param([Parameter(Mandatory=$true)][string]$Root)
$ErrorActionPreference='Stop'
$client=(Resolve-Path $Root).Path
$project=Join-Path $client 'apps/desktop/Goldtech.Desktop.SmokeTests/Goldtech.Desktop.SmokeTests.csproj'
if (-not (Test-Path $project)) { throw 'Smoke project missing; no native runtime coverage available' }
foreach ($source in Get-ChildItem (Join-Path $client 'apps/desktop') -Recurse -Filter '*.csproj') {
    if (-not (Test-Path (Join-Path $source.DirectoryName 'packages.lock.json'))) { throw "Reviewed dependency lock missing for $($source.Name)" }
}

$out=Join-Path (Split-Path $PSScriptRoot) '.tmp/desktop-publish'
$reports=Join-Path (Split-Path $PSScriptRoot) '.tmp/desktop-smoke'
foreach ($entry in @(@('Goldtech.Desktop','app'),@('Goldtech.Desktop.SmokeTests','smoke'))) {
    $source=Join-Path $client ('apps/desktop/'+$entry[0]+'/'+$entry[0]+'.csproj')
    & dotnet publish $source -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o (Join-Path $out $entry[1])
    if ($LASTEXITCODE -ne 0) { throw 'Locked Windows publish failed' }
}
$hostExe=Join-Path $out 'smoke/Goldtech.Desktop.SmokeTests.exe'
$process=Start-Process -FilePath $hostExe -ArgumentList @('--demo','--out',"`"$reports`"",'--expect-scale','1') -PassThru
if (-not $process.WaitForExit(120000)) { $process.Kill(); throw 'Native smoke timed out' }
if ($process.ExitCode -ne 0) { throw "Native smoke failed: $($process.ExitCode)" }
if (-not (Test-Path (Join-Path $reports 'result.json'))) { throw 'Native smoke report missing' }
Write-Output 'Automated Windows smoke passed; interactive Windows UI acceptance remains UNVERIFIED'
