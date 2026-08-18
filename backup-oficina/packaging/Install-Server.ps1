[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageRoot,

    [string]$StorageRoot = "X:\Backups_Oficina",

    [string]$EnrollmentCode
)

$ErrorActionPreference = "Stop"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Ejecuta este instalador como administrador."
}

if ([string]::IsNullOrWhiteSpace($EnrollmentCode)) {
    $bytes = New-Object byte[] 18
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    $EnrollmentCode = [Convert]::ToBase64String($bytes).TrimEnd("=")
}

$installRoot = Join-Path $env:ProgramFiles "BackupOffice\Server"
$dataRoot = Join-Path $env:ProgramData "BackupOffice"
$serviceSource = Join-Path $PackageRoot "server-service"
$desktopSource = Join-Path $PackageRoot "server-desktop"

if (-not (Test-Path $serviceSource) -or -not (Test-Path $desktopSource)) {
    throw "El paquete no contiene server-service y server-desktop."
}

$existing = Get-Service -Name "BackupOfficeServer" -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name "BackupOfficeServer" -Force -ErrorAction SilentlyContinue
    & sc.exe delete "BackupOfficeServer" | Out-Null
}

New-Item -ItemType Directory -Path $installRoot -Force | Out-Null
New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
New-Item -ItemType Directory -Path $StorageRoot -Force | Out-Null
Copy-Item $serviceSource (Join-Path $installRoot "Service") -Recurse -Force
Copy-Item $desktopSource (Join-Path $installRoot "Desktop") -Recurse -Force

$certificate = Get-ChildItem Cert:\LocalMachine\My |
    Where-Object Subject -eq "CN=BackupOfficeServer" |
    Select-Object -First 1
if (-not $certificate) {
    $certificate = New-SelfSignedCertificate `
        -Subject "CN=BackupOfficeServer" `
        -DnsName @($env:COMPUTERNAME) `
        -CertStoreLocation "Cert:\LocalMachine\My" `
        -FriendlyName "BackupOffice Server HTTPS" `
        -NotAfter (Get-Date).AddYears(5)
}

$certificateDirectory = Join-Path $dataRoot "certificates"
New-Item -ItemType Directory -Path $certificateDirectory -Force | Out-Null
Export-Certificate -Cert $certificate -FilePath (Join-Path $certificateDirectory "BackupOfficeServer.cer") -Force | Out-Null

$settingsPath = Join-Path $installRoot "Service\appsettings.json"
$settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
$settings.ConnectionStrings.BackupDatabase = "Data Source=$dataRoot\backup-office.db"
$settings.BackupOffice.EnrollmentCode = $EnrollmentCode
$settings.BackupOffice.StorageRoot = $StorageRoot
$settings | ConvertTo-Json -Depth 10 | Set-Content $settingsPath -Encoding UTF8

$serviceExecutable = Join-Path $installRoot "Service\BackupOffice.Server.Service.exe"
& sc.exe create "BackupOfficeServer" binPath= "`"$serviceExecutable`"" start= auto DisplayName= "BackupOffice Server" | Out-Null
& sc.exe description "BackupOfficeServer" "Coordinador central de respaldos de la oficina." | Out-Null

if (-not (Get-NetFirewallRule -DisplayName "BackupOffice HTTPS" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule `
        -DisplayName "BackupOffice HTTPS" `
        -Direction Inbound `
        -Action Allow `
        -Protocol TCP `
        -LocalPort 7443 `
        -Profile Private | Out-Null
}

Start-Service -Name "BackupOfficeServer"
Write-Host "Servidor instalado correctamente."
Write-Host "URL para agentes: https://$($env:COMPUTERNAME):7443"
Write-Host "Código de vinculación: $EnrollmentCode"
Write-Host "Certificado para agentes: $certificateDirectory\BackupOfficeServer.cer"
