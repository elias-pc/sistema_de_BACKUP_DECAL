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
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Ejecuta este instalador como administrador."
}

$installRoot = Join-Path $env:ProgramFiles "BackupOffice\Agent"
$dataRoot = Join-Path $env:ProgramData "BackupOffice\Agent"
$serviceSource = Join-Path $PackageRoot "agent-service"
$traySource = Join-Path $PackageRoot "agent-tray"

if (-not (Test-Path $serviceSource) -or -not (Test-Path $traySource)) {
    throw "El paquete no contiene agent-service y agent-tray."
}

Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null

$existing = Get-Service -Name "BackupOfficeAgent" -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name "BackupOfficeAgent" -Force -ErrorAction SilentlyContinue
    & sc.exe delete "BackupOfficeAgent" | Out-Null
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
}
$settingsPath = Join-Path $dataRoot "agent.json"
$agentSettings | ConvertTo-Json | Set-Content $settingsPath -Encoding UTF8
& icacls.exe $dataRoot /inheritance:r /grant:r "SYSTEM:(OI)(CI)F" "Administrators:(OI)(CI)F" | Out-Null

$serviceExecutable = Join-Path $installRoot "Service\BackupOffice.Agent.Service.exe"
& sc.exe create "BackupOfficeAgent" binPath= "`"$serviceExecutable`"" start= auto DisplayName= "BackupOffice Agent" | Out-Null
& sc.exe description "BackupOfficeAgent" "Agente local de respaldos de la oficina." | Out-Null
Start-Service -Name "BackupOfficeAgent"

$trayExecutable = Join-Path $installRoot "Tray\BackupOffice.Agent.Tray.exe"
New-ItemProperty `
    -Path "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run" `
    -Name "BackupOfficeAgentTray" `
    -Value "`"$trayExecutable`" --background" `
    -PropertyType String `
    -Force | Out-Null

Write-Host "Agente instalado. Debe aparecer en el panel dentro de un minuto."
