[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Root
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$clientRoot = (Resolve-Path -LiteralPath $Root).Path
$project = Join-Path $clientRoot 'apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj'
if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    throw "Desktop unit test project missing: $project"
}

foreach ($source in Get-ChildItem (Join-Path $clientRoot 'apps/desktop') -Recurse -Filter '*.csproj') {
    if (-not (Test-Path (Join-Path $source.DirectoryName 'packages.lock.json'))) { throw "Reviewed dependency lock missing for $($source.Name)" }
}

$integrationRoot = Split-Path -Parent $PSScriptRoot
$results = Join-Path $integrationRoot ('.tmp/desktop-unit-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $results -Force | Out-Null
$trx = Join-Path $results 'desktop-unit.trx'
$checker = Join-Path $PSScriptRoot 'check-trx.py'

# Client checkout dependencies are owned by the desktop team. Do not generate or
# alter their tracked dependency locks from this integration gate.
if (-not (Test-Path (Join-Path (Split-Path $project) 'packages.lock.json'))) { throw 'Reviewed desktop dependency lock required' }
Push-Location $clientRoot
try {
    & dotnet restore $project '--locked-mode'
    if ($LASTEXITCODE -ne 0) { throw "Desktop restore failed with exit $LASTEXITCODE" }

    $env:XUNIT_PRINT_MAX_STRING_LENGTH = '0'
    & dotnet test $project -c Release --no-restore --filter 'Kind!=Integration' --logger 'trx;LogFileName=desktop-unit.trx' --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw "Desktop unit tests failed with exit $LASTEXITCODE" }

    if (-not (Test-Path -LiteralPath $trx -PathType Leaf)) {
        throw 'Desktop tests did not produce the required TRX execution evidence.'
    }
    & python $checker $trx --inventory (Join-Path $integrationRoot "infra/ci/test-inventory.json")
    if ($LASTEXITCODE -ne 0) { throw 'Desktop TRX execution evidence failed validation.' }
}
finally {
    Pop-Location
}
Write-Output "Desktop unit verification passed. TRX: $trx"
