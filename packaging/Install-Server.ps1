[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageRoot,

    [string]$StorageRoot = "X:\Backups_Oficina",

    [string]$EnrollmentCode
)

$ErrorActionPreference = "Stop"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Ejecuta este instalador como administrador."
}
if ($PSVersionTable.PSVersion.Major -lt 4) {
    throw "Se requiere Windows PowerShell 4.0 o superior."
}
if (-not [Environment]::Is64BitOperatingSystem) {
    throw "El servidor debe usar Windows de 64 bits."
}

if ($StorageRoot -notmatch '^[A-Za-z]:\\') {
    throw "StorageRoot debe ser una ruta absoluta, por ejemplo E:\Backups_Oficina."
}

$prerequisitesScript = Join-Path $PackageRoot "Test-ServerPrerequisites.ps1"
if (Test-Path $prerequisitesScript -PathType Leaf) {
    & $prerequisitesScript -PackageRoot $PackageRoot -StorageRoot $StorageRoot
}

$storageDriveRoot = [IO.Path]::GetPathRoot($StorageRoot)
if ([string]::IsNullOrWhiteSpace($storageDriveRoot) -or -not (Test-Path $storageDriveRoot)) {
    throw "La unidad de respaldo no está disponible: $storageDriveRoot"
}

$storageDriveLetter = $storageDriveRoot.Substring(0, 1)
$storageVolume = Get-Volume -DriveLetter $storageDriveLetter -ErrorAction Stop
if ($storageVolume.FileSystem -ne "NTFS") {
    throw "La unidad $storageDriveRoot debe estar formateada como NTFS. Formato actual: $($storageVolume.FileSystem)."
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

$sourceServiceExecutable = Join-Path $serviceSource "BackupOffice.Server.Service.exe"
$sourceDesktopExecutable = Join-Path $desktopSource "BackupOffice.Server.Desktop.exe"
if (-not (Test-Path $sourceServiceExecutable -PathType Leaf)) {
    throw "No se encontró $sourceServiceExecutable. Usa el paquete compilado del servidor."
}
if (-not (Test-Path $sourceDesktopExecutable -PathType Leaf)) {
    throw "No se encontró $sourceDesktopExecutable. Usa el paquete compilado del servidor."
}

$existing = Get-Service -Name "BackupOfficeServer" -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name "BackupOfficeServer" -Force -ErrorAction SilentlyContinue
    & sc.exe delete "BackupOfficeServer" | Out-Null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if (-not (Get-Service -Name "BackupOfficeServer" -ErrorAction SilentlyContinue)) {
            break
        }
        Start-Sleep -Milliseconds 500
    }
    if (Get-Service -Name "BackupOfficeServer" -ErrorAction SilentlyContinue) {
        throw "Windows todavía no liberó el servicio anterior. Reinicia el servidor e intenta de nuevo."
    }
}

if (Test-Path $installRoot -PathType Container) {
    Remove-Item $installRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $installRoot -Force | Out-Null
New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
& icacls.exe $dataRoot /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" | Out-Null
New-Item -ItemType Directory -Path $StorageRoot -Force | Out-Null
Copy-Item $serviceSource (Join-Path $installRoot "Service") -Recurse -Force
Copy-Item $desktopSource (Join-Path $installRoot "Desktop") -Recurse -Force

$certificateSubjects = @("CN=BackupOfficeServer", "CN=$($env:COMPUTERNAME)")
$certificate = Get-ChildItem Cert:\LocalMachine\My |
    Where-Object { $certificateSubjects -contains $_.Subject -and $_.NotAfter -gt (Get-Date) } |
    Select-Object -First 1
if (-not $certificate) {
    $certificateCommand = Get-Command New-SelfSignedCertificate -ErrorAction Stop
    $certificateParameters = @{
        DnsName = @($env:COMPUTERNAME)
        CertStoreLocation = "Cert:\LocalMachine\My"
    }
    if ($certificateCommand.Parameters.ContainsKey("NotAfter")) {
        $certificateParameters.NotAfter = (Get-Date).AddYears(5)
    }
    $certificate = New-SelfSignedCertificate @certificateParameters
}

$certificateDirectory = Join-Path $dataRoot "certificates"
New-Item -ItemType Directory -Path $certificateDirectory -Force | Out-Null
Export-Certificate -Cert $certificate -FilePath (Join-Path $certificateDirectory "BackupOfficeServer.cer") -Force | Out-Null
Import-Certificate `
    -FilePath (Join-Path $certificateDirectory "BackupOfficeServer.cer") `
    -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null

$settingsPath = Join-Path $installRoot "Service\appsettings.json"
$settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
$settings.ConnectionStrings.BackupDatabase = "Data Source=$dataRoot\backup-office.db"
$settings.BackupOffice.EnrollmentCode = $EnrollmentCode
$settings.BackupOffice.StorageRoot = $StorageRoot
$certificateSubjectName = $certificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
if ([string]::IsNullOrWhiteSpace($certificateSubjectName)) {
    throw "No se pudo obtener el nombre simple del certificado HTTPS."
}
$settings.Kestrel.Endpoints.Https.Certificate.Subject = $certificateSubjectName
$settings | ConvertTo-Json -Depth 10 | Set-Content $settingsPath -Encoding UTF8

$desktopDataRoot = Join-Path $dataRoot "Desktop"
New-Item -ItemType Directory -Path $desktopDataRoot -Force | Out-Null
$serverUrl = "https://$($env:COMPUTERNAME):7443"
@{
    ServerBaseUrl = $serverUrl
    RefreshSeconds = 15
} | ConvertTo-Json | Set-Content (Join-Path $desktopDataRoot "desktop.json") -Encoding UTF8

$serviceExecutable = Join-Path $installRoot "Service\BackupOffice.Server.Service.exe"
& sc.exe create "BackupOfficeServer" binPath= "`"$serviceExecutable`"" start= auto DisplayName= "BackupOffice Server" | Out-Null
& sc.exe description "BackupOfficeServer" "Coordinador central de respaldos de la oficina." | Out-Null
& sc.exe failure "BackupOfficeServer" reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null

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
$service = Get-Service -Name "BackupOfficeServer"
$service.WaitForStatus("Running", [TimeSpan]::FromSeconds(30))

$commonDesktop = [Environment]::GetFolderPath("CommonDesktopDirectory")
$shortcutPath = Join-Path $commonDesktop "BackupOffice - Panel.lnk"
$desktopExecutable = Join-Path $installRoot "Desktop\BackupOffice.Server.Desktop.exe"
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $desktopExecutable
$shortcut.WorkingDirectory = Split-Path -Parent $desktopExecutable
$shortcut.Description = "Panel de administración de BackupOffice"
$shortcut.Save()

$certificatePath = Join-Path $certificateDirectory "BackupOfficeServer.cer"
$installationInfoPath = Join-Path $dataRoot "installation-info.txt"
@(
    "Servidor BackupOffice instalado: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    "URL=$serverUrl"
    "EnrollmentCode=$EnrollmentCode"
    "Certificate=$certificatePath"
    "StorageRoot=$StorageRoot"
) | Set-Content $installationInfoPath -Encoding UTF8
& icacls.exe $installationInfoPath /inheritance:r /grant:r "*S-1-5-18:F" "*S-1-5-32-544:F" | Out-Null

$testScript = Join-Path $PackageRoot "Test-Server.ps1"
if (Test-Path $testScript -PathType Leaf) {
    & $testScript -ServerName $env:COMPUTERNAME -StorageRoot $StorageRoot
}

Write-Host "Servidor instalado correctamente."
Write-Host "URL para agentes: $serverUrl"
Write-Host "Código de vinculación: $EnrollmentCode"
Write-Host "Certificado para agentes: $certificatePath"
Write-Host "Datos de instalación: $installationInfoPath"
