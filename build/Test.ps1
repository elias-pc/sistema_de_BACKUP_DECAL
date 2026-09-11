[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [ValidateRange(0, 100)]
    [int]$MinimumLineCoverage = 45
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$resultsRoot = Join-Path $projectRoot "artifacts\test-results"

if (Test-Path $resultsRoot -PathType Container) {
    Remove-Item $resultsRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $resultsRoot -Force | Out-Null

$dotnet = "dotnet"
$sdk = & $dotnet --version 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($sdk) -or -not $sdk.StartsWith("10.")) {
    $userDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path $userDotnet -PathType Leaf) {
        $dotnet = $userDotnet
        $sdk = & $dotnet --version
    }
}

if ([string]::IsNullOrWhiteSpace($sdk) -or -not $sdk.StartsWith("10.")) {
    throw "Se requiere .NET SDK 10. Versión encontrada: $sdk"
}

& $dotnet restore (Join-Path $projectRoot "BackupOffice.sln")
if ($LASTEXITCODE -ne 0) { throw "Falló la restauración de paquetes." }

& $dotnet test (Join-Path $projectRoot "BackupOffice.sln") `
    -c $Configuration `
    --no-restore `
    --results-directory $resultsRoot `
    --logger "trx;LogFileName=BackupOffice.Tests.trx" `
    --collect "XPlat Code Coverage"
if ($LASTEXITCODE -ne 0) { throw "Fallaron las pruebas automatizadas." }

$coveragePath = Get-ChildItem $resultsRoot -Recurse -File -Filter "coverage.cobertura.xml" |
    Select-Object -First 1
if (-not $coveragePath) {
    throw "No se generó el informe de cobertura Cobertura."
}

[xml]$coverage = Get-Content $coveragePath.FullName -Raw
$lineCoverage = [Math]::Round([double]$coverage.coverage."line-rate" * 100, 2)
if ($lineCoverage -lt $MinimumLineCoverage) {
    throw "Cobertura de líneas insuficiente: $lineCoverage% (mínimo $MinimumLineCoverage%)."
}

Write-Host "Cobertura de líneas: $lineCoverage% (mínimo $MinimumLineCoverage%)"
Write-Host "Pruebas y cobertura terminadas en $resultsRoot"
