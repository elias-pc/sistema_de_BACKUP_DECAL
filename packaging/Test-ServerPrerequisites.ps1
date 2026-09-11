[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageRoot,

    [Parameter(Mandatory = $true)]
    [string]$StorageRoot
)

$ErrorActionPreference = "Stop"
$failures = New-Object System.Collections.Generic.List[string]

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

Invoke-Check "PowerShell compatible" {
    if ($PSVersionTable.PSVersion.Major -lt 4) {
        throw "Se requiere Windows PowerShell 4.0 o superior."
    }
    Write-Host "    Versión: $($PSVersionTable.PSVersion)"
}

Invoke-Check "Sistema operativo de 64 bits" {
    if (-not [Environment]::Is64BitOperatingSystem) {
        throw "BackupOffice Server requiere Windows de 64 bits."
    }
}

Invoke-Check "Componentes de administración disponibles" {
    foreach ($command in @("Get-Volume", "New-SelfSignedCertificate", "Export-Certificate", "Import-Certificate", "Get-NetFirewallRule", "New-NetFirewallRule", "Get-NetTCPConnection", "icacls.exe", "sc.exe")) {
        if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
            throw "No está disponible el comando $command. Instala las actualizaciones de administración de Windows."
        }
    }

    $certificateCommand = Get-Command New-SelfSignedCertificate -ErrorAction Stop
    foreach ($parameter in @("DnsName", "CertStoreLocation")) {
        if (-not $certificateCommand.Parameters.ContainsKey($parameter)) {
            throw "New-SelfSignedCertificate no admite el parámetro requerido: $parameter"
        }
    }
}

Invoke-Check "Puerto TCP 7443 disponible" {
    $existingService = Get-Service -Name "BackupOfficeServer" -ErrorAction SilentlyContinue
    $listener = Get-NetTCPConnection -LocalPort 7443 -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($listener -and -not $existingService) {
        throw "El puerto 7443 ya está en uso por otro proceso (PID $($listener.OwningProcess))."
    }
}

Invoke-Check "Paquete del servidor completo" {
    foreach ($path in @(
        (Join-Path $PackageRoot "server-service\BackupOffice.Server.Service.exe"),
        (Join-Path $PackageRoot "server-desktop\BackupOffice.Server.Desktop.exe"))) {
        if (-not (Test-Path $path -PathType Leaf)) {
            throw "No se encontró $path."
        }
    }
}

Invoke-Check "Unidad de almacenamiento disponible y NTFS" {
    if ($StorageRoot -notmatch '^[A-Za-z]:\\') {
        throw "StorageRoot debe ser una ruta absoluta, por ejemplo F:\\Backups_Oficina."
    }
    $driveRoot = [IO.Path]::GetPathRoot($StorageRoot)
    if (-not (Test-Path $driveRoot -PathType Container)) {
        throw "No está disponible la unidad $driveRoot."
    }
    $volume = Get-Volume -DriveLetter $driveRoot.Substring(0, 1) -ErrorAction Stop
    if ($volume.FileSystem -ne "NTFS") {
        throw "La unidad $driveRoot debe usar NTFS. Formato actual: $($volume.FileSystem)."
    }
}

$osVersion = [Environment]::OSVersion.Version
if ($osVersion.Major -eq 6 -and $osVersion.Minor -eq 3) {
    Invoke-Check "Visual C++ Redistributable x64 para Server 2012 R2" {
        $runtimePath = "HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64"
        $runtime = Get-ItemProperty $runtimePath -ErrorAction SilentlyContinue
        if ($null -eq $runtime -or $runtime.Installed -ne 1) {
            throw "Instala Microsoft Visual C++ 2015-2019 Redistributable x64 antes de continuar."
        }
    }

    Invoke-Check "Universal C Runtime para Server 2012 R2" {
        $ucrtApiSet = Join-Path $env:WINDIR "System32\\api-ms-win-crt-runtime-l1-1-0.dll"
        $ucrtBase = Join-Path $env:WINDIR "System32\\ucrtbase.dll"
        if (-not (Test-Path $ucrtApiSet -PathType Leaf) -or -not (Test-Path $ucrtBase -PathType Leaf)) {
            throw "Falta Universal C Runtime. Instala la actualización Microsoft KB2999226 (requiere KB2919355) mediante Windows Update y reinicia el servidor."
        }
    }
}

if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "Prerrequisitos del servidor FALLIDOS: $($failures.Count) comprobación(es)." -ForegroundColor Red
    throw "Corrige los prerrequisitos antes de ejecutar Install-Server.ps1."
}

Write-Host ""
Write-Host "Prerrequisitos del servidor CORRECTOS." -ForegroundColor Green
