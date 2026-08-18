# Compilación y publicación

## Requisitos del equipo de desarrollo

- Windows 11 o Windows Server con interfaz gráfica.
- .NET SDK 10.
- PowerShell 5.1 o superior.
- Acceso a NuGet para restaurar EF Core y los reference assemblies de .NET 4.8.

## Comando

Abrir PowerShell en la raíz del proyecto y ejecutar:

```powershell
.\build\Build.ps1 -Configuration Release
```

Los archivos publicados se generan en:

```text
artifacts\publish\server-service
artifacts\publish\server-desktop
artifacts\publish\agent-service
artifacts\publish\agent-tray
```

## Instalación de laboratorio

Primero instalar el servidor:

```powershell
.\packaging\Install-Server.ps1 `
  -PackageRoot .\artifacts\publish `
  -StorageRoot X:\Backups_Oficina
```

Luego copiar el certificado público y el paquete a cada cliente y ejecutar:

```powershell
.\packaging\Install-Agent.ps1 `
  -PackageRoot .\artifacts\publish `
  -ServerUrl https://NOMBRE-SERVIDOR:7443 `
  -EnrollmentCode CODIGO-MOSTRADO-POR-EL-SERVIDOR `
  -CertificatePath .\BackupOfficeServer.cer `
  -WindowsUser usuario1
```

No desplegar primero en las ocho máquinas. Validar el flujo completo con un
servidor y una PC piloto antes del despliegue general.
