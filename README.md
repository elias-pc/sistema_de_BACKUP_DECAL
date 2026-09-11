# BackupOffice

> **Raíz de esta versión:** la raíz de este repositorio. En la estación de trabajo
> original corresponde a `E:\USUARIO\escritorio\BackupOffice-v0.1.0-source\BackupOffice-codigo-piloto`.
>
> Después de `git clone`, se debe compilar desde la carpeta clonada. No usar la
> carpeta superior `BackupOffice-v0.1.0-source`: contiene una copia anterior y
> otra raíz Git, por lo que no representa esta versión.

Sistema centralizado de respaldos para equipos Windows en grupo de trabajo.

## Componentes

- `BackupOffice.Server.Service`: coordinador, API HTTPS, SQLite y programación.
- `BackupOffice.Server.Desktop`: panel WPF para Windows Server 2019 y piloto
  compatible con Windows Server 2012 R2 x64.
- `BackupOffice.Agent.Service`: agente compatible con Windows 10 Pro 22H2.
- `BackupOffice.Agent.Tray`: recordatorios dentro de la sesión del usuario.
- `BackupOffice.Contracts`: contratos compartidos entre servidor y agentes.

## Tecnologías aprobadas

- Servidor: .NET 10 LTS, ASP.NET Core y EF Core SQLite.
- Panel: WPF sobre .NET 10.
- Agente y notificador: .NET Framework 4.8.
- Comunicación: HTTPS saliente desde los agentes.

## Estado

El punto de control actual incluye registro de agentes, heartbeat, programación,
cola de órdenes, recordatorio local, transferencia HTTPS por fragmentos,
reanudación, manifiestos, verificación SHA-256 e instantáneas NTFS optimizadas.

La compilación y las pruebas automatizadas deben ejecutarse en Windows porque
el proyecto contiene WPF, servicios de Windows y un agente para .NET Framework 4.8.
El script de compilación ya produce dos ZIP piloto con instalación, diagnóstico
y desinstalación, y no empaqueta si alguna prueba falla. El empaquetado MSI/EXE
final se realizará después de validar una PC piloto.

El respaldo incremental v2 está incorporado detrás de flags y permanece
desactivado por defecto. Los agentes actuales usan el protocolo v1 sin cambios.
VHDX y VSS no se activan hasta validar montaje, recuperación y permisos en un
servidor de laboratorio.

## Inicio rápido para desarrolladores

Abrir PowerShell en esta carpeta y ejecutar:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" restore .\BackupOffice.sln
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build .\BackupOffice.sln -c Release --no-restore
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test .\BackupOffice.sln -c Release --no-restore
```

No ejecutar instaladores contra el servidor piloto como parte del desarrollo.

Consulta `docs/PILOT_INSTALLATION.md` para probar servidor y conectividad con
una PC, `docs/SERVER_2012_R2.md` para el piloto en Server 2012 R2,
`docs/TESTING.md` para ejecutar la suite y
`docs/IMPLEMENTATION_PLAN.md` para el orden de implementación.

Antes de colaborar o preparar GitHub, leer:

- [`docs/DEVELOPER_ONBOARDING.md`](docs/DEVELOPER_ONBOARDING.md)
- [`docs/BACKUP_INCREMENTAL_ARCHITECTURE.md`](docs/BACKUP_INCREMENTAL_ARCHITECTURE.md)
- [`docs/GITHUB_PUBLICATION_CHECKLIST.md`](docs/GITHUB_PUBLICATION_CHECKLIST.md)
