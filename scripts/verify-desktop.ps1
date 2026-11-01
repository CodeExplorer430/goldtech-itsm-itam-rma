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

$integrationRoot = Split-Path -Parent $PSScriptRoot
$results = Join-Path $integrationRoot ('.tmp/desktop-unit-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $results -Force | Out-Null
$trx = Join-Path $results 'desktop-unit.trx'
$checker = Join-Path $PSScriptRoot 'check-trx.py'

# Client checkout dependencies are owned by the desktop team. Do not generate or
# alter their tracked dependency locks from this integration gate.
Write-Warning 'Desktop restore uses existing project version references; this gate does not claim lock-file reproducibility.'
Push-Location $clientRoot
try {
    & dotnet restore $project '-p:RestorePackagesWithLockFile=false'
    if ($LASTEXITCODE -ne 0) { throw "Desktop restore failed with exit $LASTEXITCODE" }

    & dotnet test $project -c Release --no-restore --filter 'Kind!=Integration' --logger 'trx;LogFileName=desktop-unit.trx' --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw "Desktop unit tests failed with exit $LASTEXITCODE" }

    if (-not (Test-Path -LiteralPath $trx -PathType Leaf)) {
        throw 'Desktop tests did not produce the required TRX execution evidence.'
    }
    & python $checker $trx
    if ($LASTEXITCODE -ne 0) { throw 'Desktop TRX execution evidence failed validation.' }
}
finally {
    Pop-Location
}
Write-Output "Desktop unit verification passed. TRX: $trx"
