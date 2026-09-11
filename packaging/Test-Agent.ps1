[CmdletBinding()]
param(
    [string]$ServerUrl
)

$ErrorActionPreference = "Stop"
$failures = New-Object System.Collections.Generic.List[string]

function Invoke-DirectHealthRequest {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Uri
    )

    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($null -eq $curl) {
        throw "No se encontró curl.exe. Windows 10 22H2 lo incluye de forma predeterminada."
    }

    $responseBody = & $curl.Source --ipv4 --noproxy "*" --silent --show-error --fail `
        --connect-timeout 15 --max-time 20 $Uri 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "curl.exe no pudo validar HTTPS: $($responseBody -join ' ')"
    }
    return (($responseBody -join "") | ConvertFrom-Json)
}
$settingsPath = Join-Path $env:ProgramData "BackupOffice\Agent\agent.json"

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

$agentSettings = $null
Invoke-Check "Configuración del agente creada" {
    if (-not (Test-Path $settingsPath -PathType Leaf)) {
        throw "No se encontró $settingsPath."
    }
    $script:agentSettings = Get-Content $settingsPath -Raw | ConvertFrom-Json
}

if ([string]::IsNullOrWhiteSpace($ServerUrl) -and $agentSettings) {
    $ServerUrl = $agentSettings.ServerBaseUrl
}

Invoke-Check "Servicio BackupOfficeAgent iniciado" {
    $service = Get-Service -Name "BackupOfficeAgent" -ErrorAction Stop
    if ($service.Status -ne "Running") {
        throw "Estado actual: $($service.Status)."
    }
    if ($service.StartType -ne "Automatic") {
        throw "Tipo de inicio actual: $($service.StartType)."
    }
}

Invoke-Check "Ejecutables del agente instalados" {
    $servicePath = Join-Path $env:ProgramFiles "BackupOffice\Agent\Service\BackupOffice.Agent.Service.exe"
    $trayPath = Join-Path $env:ProgramFiles "BackupOffice\Agent\Tray\BackupOffice.Agent.Tray.exe"
    if (-not (Test-Path $servicePath -PathType Leaf)) {
        throw "No se encontró $servicePath."
    }
    if (-not (Test-Path $trayPath -PathType Leaf)) {
        throw "No se encontró $trayPath."
    }
}

Invoke-Check "Agente registrado en el servidor" {
    $current = Get-Content $settingsPath -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace([string]$current.DeviceId)) {
        throw "DeviceId todavía está vacío."
    }
    if ([string]::IsNullOrWhiteSpace([string]$current.ProtectedAgentToken)) {
        throw "El token protegido todavía está vacío."
    }
}

Invoke-Check "Inicio automático del recordatorio configurado" {
$runValue = (Get-ItemProperty `
        -Path "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run" `
        -ErrorAction Stop).BackupOfficeAgentTray
    if ([string]::IsNullOrWhiteSpace($runValue)) {
        throw "El valor del registro está vacío."
    }
}

Invoke-Check "Conectividad TCP con el servidor" {
    if ([string]::IsNullOrWhiteSpace($ServerUrl)) {
        throw "No se pudo determinar ServerUrl."
    }
    $uri = [Uri]$ServerUrl
    $result = Test-NetConnection -ComputerName $uri.Host -Port $uri.Port -WarningAction SilentlyContinue
    if (-not $result.TcpTestSucceeded) {
        throw "No responde $($uri.Host):$($uri.Port)."
    }
}

Invoke-Check "API HTTPS saludable y certificado confiable" {
    $health = Invoke-DirectHealthRequest -Uri "$($ServerUrl.TrimEnd('/'))/api/v1/health"
    if ($health.status -ne "ok") {
        throw "La API no devolvió status=ok."
    }
}

Invoke-Check "Archivo de registro disponible" {
    $logDirectory = Join-Path $env:ProgramData "BackupOffice\Agent\Logs"
    $latest = Get-ChildItem $logDirectory -Filter "*.log" -ErrorAction Stop |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if (-not $latest) {
        throw "Todavía no existe un archivo de log."
    }
    Write-Host "    Log: $($latest.FullName)"
}

if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "Prueba del agente FALLIDA: $($failures.Count) comprobación(es)." -ForegroundColor Red
    throw "La prueba del agente encontró errores."
}

Write-Host ""
Write-Host "Prueba del agente CORRECTA." -ForegroundColor Green
Write-Host "El equipo debe aparecer conectado en el panel del servidor."
