# Compilación y publicación

## Requisitos del equipo de desarrollo

- Windows 11 o Windows Server con interfaz gráfica.
- .NET SDK 10.
- PowerShell 5.1 o superior.
- Acceso a NuGet para restaurar EF Core y los reference assemblies de .NET 4.8.

## Comando

Abrir PowerShell en la raíz del proyecto y ejecutar:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
& .\build\Build.ps1 -Configuration Release
```

El build restaura, compila, ejecuta las pruebas automatizadas y solo después
publica y comprime los paquetes piloto. Para ejecutar pruebas con cobertura y
resultado TRX sin generar paquetes:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
& .\build\Test.ps1 -Configuration Release
```

Los resultados se guardan en `artifacts\test-results`.

Los archivos publicados se generan en:

```text
artifacts\publish\server-service
artifacts\publish\server-desktop
artifacts\publish\agent-service
artifacts\publish\agent-tray
```

Los paquetes listos para la prueba piloto se generan en:

```text
artifacts\packages\BackupOffice-Server-Pilot.zip
artifacts\packages\BackupOffice-Agent-Pilot.zip
artifacts\packages\BackupOffice-Pilot-SHA256.txt
```

## Instalación de laboratorio

Extraer `BackupOffice-Server-Pilot.zip` en el servidor y ejecutar desde esa
carpeta:

```powershell
& .\Install-Server.ps1 -PackageRoot . -StorageRoot "E:\Backups_Oficina"
```

Sustituir `E:` por la letra real del disco externo. El instalador no continuará
si la unidad no existe o no está en NTFS.

Después, extraer `BackupOffice-Agent-Pilot.zip` en una PC de prueba, copiar allí
el certificado público producido por el servidor y ejecutar:

```powershell
& .\Install-Agent.ps1 -PackageRoot . -ServerUrl "https://NOMBRE-SERVIDOR:7443" -EnrollmentCode "CODIGO-MOSTRADO-POR-EL-SERVIDOR" -CertificatePath ".\BackupOfficeServer.cer" -WindowsUser "usuario1"
```

No desplegar primero en las ocho máquinas. Validar el flujo completo con un
servidor y una PC piloto antes del despliegue general.

Consulta `docs/PILOT_INSTALLATION.md` para la prueba detallada, los criterios de
éxito y la reversión.
