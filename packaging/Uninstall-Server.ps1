[CmdletBinding()]
param(
    [switch]$RemoveConfiguration
)

$ErrorActionPreference = "Stop"
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Ejecuta este desinstalador como administrador."
}

$serviceName = "BackupOfficeServer"
$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing) {
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    & sc.exe delete $serviceName | Out-Null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) {
            break
        }
        Start-Sleep -Milliseconds 500
    }
}

$firewallRule = Get-NetFirewallRule -DisplayName "BackupOffice HTTPS" -ErrorAction SilentlyContinue
if ($firewallRule) {
    $firewallRule | Remove-NetFirewallRule
}

$commonDesktop = [Environment]::GetFolderPath("CommonDesktopDirectory")
$shortcutPath = Join-Path $commonDesktop "BackupOffice - Panel.lnk"
if (Test-Path $shortcutPath -PathType Leaf) {
    Remove-Item $shortcutPath -Force
}

$installRoot = Join-Path $env:ProgramFiles "BackupOffice\Server"
if (Test-Path $installRoot -PathType Container) {
    Remove-Item $installRoot -Recurse -Force
}

$dataRoot = Join-Path $env:ProgramData "BackupOffice"
if ($RemoveConfiguration -and (Test-Path $dataRoot -PathType Container)) {
    Remove-Item $dataRoot -Recurse -Force
    Write-Host "Se eliminó la configuración local del servidor."
}
else {
    Write-Host "Se conservaron la base de datos, el certificado y la configuración en $dataRoot."
}

Write-Host "Servidor BackupOffice desinstalado."
Write-Host "Los respaldos del disco externo no fueron eliminados."
