[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageRoot,

    [Parameter(Mandatory = $true)]
    [string]$ServerUrl,

    [Parameter(Mandatory = $true)]
    [string]$EnrollmentCode,

    [Parameter(Mandatory = $true)]
    [string]$CertificatePath,

    [string]$WindowsUser = $env:USERNAME,
    [string]$DisplayName = $env:COMPUTERNAME
)

$ErrorActionPreference = "Stop"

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
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Ejecuta este instalador como administrador."
}
if ($PSVersionTable.PSVersion.Major -lt 4) {
    throw "Se requiere Windows PowerShell 4.0 o superior."
}
if (-not [Environment]::Is64BitOperatingSystem) {
    throw "La PC cliente debe usar Windows de 64 bits."
}

$framework = Get-ItemProperty `
    -Path "HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" `
    -ErrorAction SilentlyContinue
$frameworkRelease = $framework.Release
if (-not $frameworkRelease -or $frameworkRelease -lt 528040) {
    throw ".NET Framework 4.8 no está instalado en esta PC."
}

if ([string]::IsNullOrWhiteSpace($WindowsUser) -or
    $WindowsUser.Contains("\") -or
    $WindowsUser.Contains("/")) {
    throw "WindowsUser debe contener solamente el nombre local del usuario, por ejemplo usuario1."
}
$systemDrive = $env:SystemDrive
$profilePath = Join-Path "$systemDrive\Users" $WindowsUser
if (-not (Test-Path $profilePath -PathType Container)) {
    throw "No se encontró el perfil de Windows $profilePath."
}

try {
    $serverUri = [Uri]$ServerUrl.TrimEnd("/")
}
catch {
    throw "ServerUrl no es una URL válida: $ServerUrl"
}
if ($serverUri.Scheme -ne "https" -or $serverUri.Port -le 0) {
    throw "ServerUrl debe usar HTTPS e incluir el puerto, por ejemplo https://SERVIDOR:7443."
}
if (-not (Test-Path $CertificatePath -PathType Leaf)) {
    throw "No se encontró el certificado: $CertificatePath"
}

$installRoot = Join-Path $env:ProgramFiles "BackupOffice\Agent"
$dataRoot = Join-Path $env:ProgramData "BackupOffice\Agent"
$serviceSource = Join-Path $PackageRoot "agent-service"
$traySource = Join-Path $PackageRoot "agent-tray"

if (-not (Test-Path $serviceSource) -or -not (Test-Path $traySource)) {
    throw "El paquete no contiene agent-service y agent-tray."
}

$sourceServiceExecutable = Join-Path $serviceSource "BackupOffice.Agent.Service.exe"
$sourceTrayExecutable = Join-Path $traySource "BackupOffice.Agent.Tray.exe"
if (-not (Test-Path $sourceServiceExecutable -PathType Leaf)) {
    throw "No se encontró $sourceServiceExecutable. Usa el paquete compilado del agente."
}
if (-not (Test-Path $sourceTrayExecutable -PathType Leaf)) {
    throw "No se encontró $sourceTrayExecutable. Usa el paquete compilado del agente."
}

$serverCertificate = Get-PfxCertificate -FilePath $CertificatePath
if ($null -eq $serverCertificate -or [string]::IsNullOrWhiteSpace($serverCertificate.Thumbprint)) {
    throw "No se pudo leer la huella del certificado: $CertificatePath"
}
Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null

$tcpResult = Test-NetConnection `
    -ComputerName $serverUri.Host `
    -Port $serverUri.Port `
    -WarningAction SilentlyContinue
if (-not $tcpResult.TcpTestSucceeded) {
    throw "No hay conexión TCP con $($serverUri.Host):$($serverUri.Port). Revisa red y firewall."
}

try {
    $health = Invoke-DirectHealthRequest -Uri "$($serverUri.AbsoluteUri.TrimEnd('/'))/api/v1/health"
}
catch {
    throw "El servidor respondió por TCP, pero falló HTTPS/API: $($_.Exception.Message)"
}
if ($health.status -ne "ok") {
    throw "La API del servidor no devolvió status=ok."
}

$existing = Get-Service -Name "BackupOfficeAgent" -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name "BackupOfficeAgent" -Force -ErrorAction SilentlyContinue
    & sc.exe delete "BackupOfficeAgent" | Out-Null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if (-not (Get-Service -Name "BackupOfficeAgent" -ErrorAction SilentlyContinue)) {
            break
        }
        Start-Sleep -Milliseconds 500
    }
    if (Get-Service -Name "BackupOfficeAgent" -ErrorAction SilentlyContinue) {
        throw "Windows todavía no liberó el servicio anterior. Reinicia la PC e intenta de nuevo."
    }
}

if (Test-Path $installRoot -PathType Container) {
    Remove-Item $installRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $installRoot -Force | Out-Null
New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
Copy-Item $serviceSource (Join-Path $installRoot "Service") -Recurse -Force
Copy-Item $traySource (Join-Path $installRoot "Tray") -Recurse -Force

$agentSettings = [ordered]@{
    ServerBaseUrl = $ServerUrl.TrimEnd("/")
    EnrollmentCode = $EnrollmentCode
    DisplayName = $DisplayName
    WindowsUser = $WindowsUser
    DeviceId = $null
    ProtectedAgentToken = ""
    HeartbeatSeconds = 30
    CommandPollSeconds = 15
    ServerCertificateThumbprint = $serverCertificate.Thumbprint
}
$settingsPath = Join-Path $dataRoot "agent.json"
if (Test-Path $settingsPath -PathType Leaf) {
    Copy-Item $settingsPath "$settingsPath.bak" -Force
}
$settingsJson = $agentSettings | ConvertTo-Json
[System.IO.File]::WriteAllText(
    $settingsPath,
    $settingsJson,
    (New-Object System.Text.UTF8Encoding($false)))
& icacls.exe $dataRoot /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" | Out-Null

$serviceExecutable = Join-Path $installRoot "Service\BackupOffice.Agent.Service.exe"
& sc.exe create "BackupOfficeAgent" binPath= "`"$serviceExecutable`"" start= auto DisplayName= "BackupOffice Agent" | Out-Null
& sc.exe description "BackupOfficeAgent" "Agente local de respaldos de la oficina." | Out-Null
& sc.exe failure "BackupOfficeAgent" reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
Start-Service -Name "BackupOfficeAgent"
$service = Get-Service -Name "BackupOfficeAgent"
$service.WaitForStatus("Running", [TimeSpan]::FromSeconds(30))

$trayExecutable = Join-Path $installRoot "Tray\BackupOffice.Agent.Tray.exe"
New-ItemProperty `
    -Path "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run" `
    -Name "BackupOfficeAgentTray" `
    -Value "`"$trayExecutable`" --background" `
    -PropertyType String `
    -Force | Out-Null

$registered = $false
for ($attempt = 0; $attempt -lt 30; $attempt++) {
    Start-Sleep -Seconds 2
    try {
        $currentSettings = Get-Content $settingsPath -Raw | ConvertFrom-Json
        if (-not [string]::IsNullOrWhiteSpace([string]$currentSettings.DeviceId) -and
            -not [string]::IsNullOrWhiteSpace([string]$currentSettings.ProtectedAgentToken)) {
            $registered = $true
            break
        }
    }
    catch {
        # El servicio puede estar reemplazando el archivo de forma atómica.
    }
}

if (-not $registered) {
    $logDirectory = Join-Path $dataRoot "Logs"
    throw "El servicio inició, pero no se registró en 60 segundos. Revisa los logs en $logDirectory."
}

$testScript = Join-Path $PackageRoot "Test-Agent.ps1"
if (Test-Path $testScript -PathType Leaf) {
    & $testScript -ServerUrl $serverUri.AbsoluteUri.TrimEnd("/")
}

Write-Host "Agente instalado, registrado y conectado correctamente."
Write-Host "Equipo: $DisplayName ($WindowsUser)"
Write-Host "Servidor: $($serverUri.AbsoluteUri.TrimEnd('/'))"
Write-Host "El recordatorio aparecerá al iniciar la próxima sesión de Windows."
