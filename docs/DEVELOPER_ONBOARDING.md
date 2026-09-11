# Guía de incorporación para desarrolladores

## Carpeta de trabajo correcta

En la estación de trabajo original, la raíz de esta versión es:

```text
E:\USUARIO\escritorio\BackupOffice-v0.1.0-source\BackupOffice-codigo-piloto
```

No usar `E:\USUARIO\escritorio\BackupOffice-v0.1.0-source` como raíz. Esa carpeta contiene
otra solución, archivos previos y un repositorio Git distinto; publicar ambas juntas duplicaría el
código y podría incluir archivos no revisados.

Después de clonar el repositorio, la raíz de trabajo es simplemente la carpeta creada por
`git clone`; no hace falta reproducir la ruta `E:` anterior.

## Requisitos

- Windows 10/11 o Windows Server con interfaz gráfica.
- SDK especificado en `global.json` (actualmente .NET 10).
- .NET Framework 4.8 targeting pack para agente y Tray.
- PowerShell 5.1 o superior y acceso a NuGet.

## Preparar y validar el entorno

Desde la raíz indicada:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" restore .\BackupOffice.sln
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build .\BackupOffice.sln -c Release --no-restore
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test .\BackupOffice.sln -c Release --no-restore
```

Las pruebas usan SQLite en memoria, HTTP de prueba y directorios temporales. No instalan servicios,
certificados ni reglas de firewall.

Para generar paquetes locales únicamente después de superar las pruebas:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
& .\build\Build.ps1 -Configuration Release
```

`artifacts/` contiene resultados y paquetes generados; no se comparte por Git.

## Mapa de la solución

| Ruta | Responsabilidad |
| --- | --- |
| `src/BackupOffice.Contracts` | Contratos HTTP y constantes compartidas; conservar compatibilidad v1. |
| `src/BackupOffice.Agent.Service` | Servicio .NET Framework: registro, escaneo, Outlook y transferencia. |
| `src/BackupOffice.Agent.Tray` | Recordatorios WPF en sesión de usuario. |
| `src/BackupOffice.Server.Service` | API HTTPS, SQLite, agenda, almacenamiento e incremental. |
| `src/BackupOffice.Server.Desktop` | Panel WPF administrativo. |
| `tests/BackupOffice.Server.Service.Tests` | Pruebas xUnit. |
| `packaging` | Instaladores, desinstaladores y diagnósticos. |
| `build` | Compilación, pruebas y empaquetado. |

## Flujo y restricciones importantes

1. `BackupJob` y `BackupAttempt` coordinan el flujo vigente.
2. El agente envía manifiestos y archivos por HTTPS; el servidor verifica SHA-256 antes de publicar.
3. V1 crea snapshots por fecha y reutiliza archivos NTFS idénticos.
4. V2 añade `BackupSet`, `BackupRun`, manifiesto persistente, staging, cuarentena y restauración.

No romper estas reglas:

- Nunca borrar/recrear SQLite ni usar `EnsureDeleted()`.
- No modificar el protocolo v1 ni obligar a reinstalar agentes existentes.
- No leer PST completos con `File.ReadAllBytes`; usar streams y `CancellationToken`.
- No habilitar por defecto incremental v2, chunks, VHDX o VSS.
- No quitar el cierre actual de Outlook antes de respaldar PST.
- No marcar un backup correcto antes de verificar y confirmar el staging.

Leer `BACKUP_INCREMENTAL_ARCHITECTURE.md` antes de cambiar backup, SQLite, PST o almacenamiento.

## Configuración y secretos

Nunca confirmar en Git códigos de vinculación, tokens, `agent.json`, `installation-info.txt`, bases SQLite,
logs, certificados de un servidor concreto, capturas con datos internos ni `artifacts/`. Los valores de
`appsettings.json` deben ser siempre ejemplos seguros.

Antes de proponer un cambio: añadir pruebas, ejecutar build/test, actualizar documentación y revisar
`git diff --check` y `git status --ignored`.
