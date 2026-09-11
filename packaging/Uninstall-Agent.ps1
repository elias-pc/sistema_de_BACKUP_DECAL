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

$serviceName = "BackupOfficeAgent"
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

$runPath = "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run"
Remove-ItemProperty `
    -Path $runPath `
    -Name "BackupOfficeAgentTray" `
    -ErrorAction SilentlyContinue

$installRoot = Join-Path $env:ProgramFiles "BackupOffice\Agent"
if (Test-Path $installRoot -PathType Container) {
    Remove-Item $installRoot -Recurse -Force
}

$dataRoot = Join-Path $env:ProgramData "BackupOffice\Agent"
if ($RemoveConfiguration -and (Test-Path $dataRoot -PathType Container)) {
    Remove-Item $dataRoot -Recurse -Force
    Write-Host "Se eliminó la configuración local y los logs del agente."
}
else {
    Write-Host "Se conservaron la identidad y los logs del agente en $dataRoot."
}

Write-Host "Agente BackupOffice desinstalado."
Write-Host "El certificado del servidor se conservó en el almacén de confianza de Windows."
