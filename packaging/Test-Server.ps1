[CmdletBinding()]
param(
    [string]$ServerName = $env:COMPUTERNAME,
    [string]$StorageRoot
)

$ErrorActionPreference = "Stop"
$failures = New-Object System.Collections.Generic.List[string]
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

if ([string]::IsNullOrWhiteSpace($StorageRoot)) {
    $settingsPath = Join-Path $env:ProgramFiles "BackupOffice\Server\Service\appsettings.json"
    if (Test-Path $settingsPath -PathType Leaf) {
        $installedSettings = Get-Content $settingsPath -Raw | ConvertFrom-Json
        $StorageRoot = $installedSettings.BackupOffice.StorageRoot
    }
}

function Invoke-Check {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,
        [Parameter(Mandatory = $true)]
        [scriptblock]$Action
    )

    try {
        & $Action
        Write-Host "[OK] $Name" -ForegroundColor Green
    }
    catch {
        $message = "$Name`: $($_.Exception.Message)"
        $failures.Add($message)
        Write-Host "[ERROR] $message" -ForegroundColor Red
    }
}

Invoke-Check "Servicio BackupOfficeServer iniciado" {
    $service = Get-Service -Name "BackupOfficeServer" -ErrorAction Stop
    if ($service.Status -ne "Running") {
        throw "Estado actual: $($service.Status)."
    }
    if ($service.StartType -ne "Automatic") {
        throw "Tipo de inicio actual: $($service.StartType)."
    }
}

Invoke-Check "Ejecutable del servicio instalado" {
    $path = Join-Path $env:ProgramFiles "BackupOffice\Server\Service\BackupOffice.Server.Service.exe"
    if (-not (Test-Path $path -PathType Leaf)) {
        throw "No se encontró $path."
    }
}

Invoke-Check "Panel de administración instalado" {
    $path = Join-Path $env:ProgramFiles "BackupOffice\Server\Desktop\BackupOffice.Server.Desktop.exe"
    if (-not (Test-Path $path -PathType Leaf)) {
        throw "No se encontró $path."
    }
}

Invoke-Check "Puerto TCP 7443 en escucha" {
    $listener = & netstat.exe -ano -p tcp | Where-Object {
        $_ -match '^\s*TCP\s+\S+:7443\s+\S+\s+(LISTENING|ESCUCHANDO)\s+\d+\s*$'
    } | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($listener)) {
        throw "No existe un proceso escuchando en el puerto 7443."
    }
}

Invoke-Check "API HTTPS saludable" {
    $health = Invoke-RestMethod -Uri "https://$ServerName`:7443/api/v1/health" -TimeoutSec 15
    if ($health.status -ne "ok") {
        throw "La API no devolvió status=ok."
    }
}

Invoke-Check "Panel autorizado desde la máquina servidor" {
    $null = Invoke-RestMethod -Uri "https://$ServerName`:7443/api/v1/devices" -TimeoutSec 15
}

Invoke-Check "Disco externo disponible" {
    if ([string]::IsNullOrWhiteSpace($StorageRoot)) {
        throw "No se pudo determinar StorageRoot desde la configuración."
    }
    if (-not (Test-Path $StorageRoot -PathType Container)) {
        throw "No se encontró $StorageRoot."
    }
}

Invoke-Check "Disco externo con formato NTFS" {
    if ([string]::IsNullOrWhiteSpace($StorageRoot)) {
        throw "No se pudo determinar StorageRoot desde la configuración."
    }
    $root = [IO.Path]::GetPathRoot($StorageRoot)
    $driveLetter = $root.Substring(0, 1)
    $volume = Get-Volume -DriveLetter $driveLetter -ErrorAction Stop
    if ($volume.FileSystem -ne "NTFS") {
        throw "Formato encontrado: $($volume.FileSystem)."
    }
}

if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "Prueba del servidor FALLIDA: $($failures.Count) comprobación(es)." -ForegroundColor Red
    throw "La prueba del servidor encontró errores."
}

Write-Host ""
Write-Host "Prueba del servidor CORRECTA." -ForegroundColor Green
Write-Host "URL para los agentes: https://$ServerName`:7443"
