[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputRoot = Join-Path $projectRoot "artifacts\publish"

$sdk = & dotnet --version
if (-not $sdk.StartsWith("10.")) {
    throw "Se requiere .NET SDK 10. Versión encontrada: $sdk"
}

& dotnet restore (Join-Path $projectRoot "BackupOffice.sln")
if ($LASTEXITCODE -ne 0) { throw "Falló la restauración de paquetes." }

& dotnet build (Join-Path $projectRoot "BackupOffice.sln") -c $Configuration --no-restore
if ($LASTEXITCODE -ne 0) { throw "Falló la compilación." }

$projects = @(
    @{ Path = "src\BackupOffice.Server.Service\BackupOffice.Server.Service.csproj"; Name = "server-service"; SelfContained = $true },
    @{ Path = "src\BackupOffice.Server.Desktop\BackupOffice.Server.Desktop.csproj"; Name = "server-desktop"; SelfContained = $true },
    @{ Path = "src\BackupOffice.Agent.Service\BackupOffice.Agent.Service.csproj"; Name = "agent-service"; SelfContained = $false },
    @{ Path = "src\BackupOffice.Agent.Tray\BackupOffice.Agent.Tray.csproj"; Name = "agent-tray"; SelfContained = $false }
)

foreach ($project in $projects) {
    $destination = Join-Path $outputRoot $project.Name
    $arguments = @(
        "publish",
        (Join-Path $projectRoot $project.Path),
        "-c", $Configuration,
        "--no-restore",
        "-o", $destination
    )
    if ($project.SelfContained) {
        $arguments += @("--self-contained", "true", "-r", "win-x64")
    }

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de $($project.Name)." }
}

Write-Host "Publicación terminada en $outputRoot"
