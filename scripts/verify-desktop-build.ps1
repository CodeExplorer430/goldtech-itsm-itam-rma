param([Parameter(Mandatory=$true)][string]$Root)
$ErrorActionPreference = 'Stop'
$client = (Resolve-Path $Root).Path
$project = Join-Path $client 'apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj'
if (-not (Test-Path $project)) { throw 'Desktop project missing' }
foreach ($source in Get-ChildItem (Join-Path $client 'apps/desktop') -Recurse -Filter '*.csproj') {
    if (-not (Test-Path (Join-Path $source.DirectoryName 'packages.lock.json'))) { throw "Reviewed dependency lock missing for $($source.Name)" }
}
& dotnet restore $project --locked-mode
if ($LASTEXITCODE -ne 0) { throw 'Locked WPF restore failed' }
& dotnet build $project -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'WPF build failed' }
