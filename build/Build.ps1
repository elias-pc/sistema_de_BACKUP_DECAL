[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $projectRoot "artifacts"
$outputRoot = Join-Path $artifactsRoot "publish"
$packagesRoot = Join-Path $artifactsRoot "packages"

if (Test-Path $outputRoot -PathType Container) {
    Remove-Item $outputRoot -Recurse -Force
}
if (Test-Path $packagesRoot -PathType Container) {
    Remove-Item $packagesRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
New-Item -ItemType Directory -Path $packagesRoot -Force | Out-Null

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

& $dotnet build (Join-Path $projectRoot "BackupOffice.sln") -c $Configuration --no-restore
if ($LASTEXITCODE -ne 0) { throw "Falló la compilación." }

& $dotnet test (Join-Path $projectRoot "BackupOffice.sln") -c $Configuration --no-restore --no-build
if ($LASTEXITCODE -ne 0) { throw "Fallaron las pruebas automatizadas." }

$projects = @(
    @{ Path = "src\BackupOffice.Server.Service\BackupOffice.Server.Service.csproj"; Name = "server-service"; SelfContained = $true },
    @{ Path = "src\BackupOffice.Server.Desktop\BackupOffice.Server.Desktop.csproj"; Name = "server-desktop"; SelfContained = $true },
    @{ Path = "src\BackupOffice.Agent.Service\BackupOffice.Agent.Service.csproj"; Name = "agent-service"; SelfContained = $false },
    @{ Path = "src\BackupOffice.Agent.Tray\BackupOffice.Agent.Tray.csproj"; Name = "agent-tray"; SelfContained = $false }
)

foreach ($project in $projects) {
    $destination = Join-Path $outputRoot $project.Name
    $projectPath = Join-Path $projectRoot $project.Path
    if ($project.SelfContained) {
        & $dotnet restore $projectPath -r win-x64
        if ($LASTEXITCODE -ne 0) { throw "Falló la restauración de runtime para $($project.Name)." }
    }

    $arguments = @(
        "publish",
        $projectPath,
        "-c", $Configuration,
        "--no-restore",
        "-o", $destination
    )
    if ($project.SelfContained) {
        $arguments += @("--self-contained", "true", "-r", "win-x64")
    }

    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de $($project.Name)." }
}

$serverPackageRoot = Join-Path $packagesRoot "server"
$agentPackageRoot = Join-Path $packagesRoot "agent"
New-Item -ItemType Directory -Path $serverPackageRoot -Force | Out-Null
New-Item -ItemType Directory -Path $agentPackageRoot -Force | Out-Null

Copy-Item (Join-Path $outputRoot "server-service") $serverPackageRoot -Recurse -Force
Copy-Item (Join-Path $outputRoot "server-desktop") $serverPackageRoot -Recurse -Force
Copy-Item (Join-Path $projectRoot "packaging\Install-Server.ps1") $serverPackageRoot -Force
Copy-Item (Join-Path $projectRoot "packaging\Test-ServerPrerequisites.ps1") $serverPackageRoot -Force
Copy-Item (Join-Path $projectRoot "packaging\Test-Server.ps1") $serverPackageRoot -Force
Copy-Item (Join-Path $projectRoot "packaging\Uninstall-Server.ps1") $serverPackageRoot -Force
Copy-Item (Join-Path $projectRoot "docs\PILOT_INSTALLATION.md") (Join-Path $serverPackageRoot "INSTRUCCIONES-PILOTO.md") -Force

Copy-Item (Join-Path $outputRoot "agent-service") $agentPackageRoot -Recurse -Force
Copy-Item (Join-Path $outputRoot "agent-tray") $agentPackageRoot -Recurse -Force
Copy-Item (Join-Path $projectRoot "packaging\Install-Agent.ps1") $agentPackageRoot -Force
Copy-Item (Join-Path $projectRoot "packaging\Test-Agent.ps1") $agentPackageRoot -Force
Copy-Item (Join-Path $projectRoot "packaging\Uninstall-Agent.ps1") $agentPackageRoot -Force
Copy-Item (Join-Path $projectRoot "docs\PILOT_INSTALLATION.md") (Join-Path $agentPackageRoot "INSTRUCCIONES-PILOTO.md") -Force

$serverArchive = Join-Path $packagesRoot "BackupOffice-Server-Pilot.zip"
$agentArchive = Join-Path $packagesRoot "BackupOffice-Agent-Pilot.zip"
Compress-Archive -Path (Join-Path $serverPackageRoot "*") -DestinationPath $serverArchive -CompressionLevel Optimal
Compress-Archive -Path (Join-Path $agentPackageRoot "*") -DestinationPath $agentArchive -CompressionLevel Optimal

$checksumPath = Join-Path $packagesRoot "BackupOffice-Pilot-SHA256.txt"
@($serverArchive, $agentArchive) |
    ForEach-Object {
        $hash = Get-FileHash $_ -Algorithm SHA256
        "{0} *{1}" -f $hash.Hash, (Split-Path $_ -Leaf)
    } |
    Set-Content $checksumPath -Encoding ASCII

Write-Host "Publicación terminada en $outputRoot"
Write-Host "Paquete del servidor: $serverArchive"
Write-Host "Paquete del agente: $agentArchive"
Write-Host "Sumas SHA256: $checksumPath"
