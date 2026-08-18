# Backup Oficina

Sistema centralizado de respaldos para equipos Windows en grupo de trabajo.

## Componentes

- `BackupOffice.Server.Service`: coordinador, API HTTPS, SQLite y programación.
- `BackupOffice.Server.Desktop`: panel WPF para Windows Server 2019.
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

La compilación y las pruebas de integración deben ejecutarse en Windows porque
el proyecto contiene WPF, servicios de Windows y un agente para .NET Framework 4.8.
El empaquetado MSI/EXE final se realizará después de validar una PC piloto.

Consulta `docs/IMPLEMENTATION_PLAN.md` para el orden de implementación.
