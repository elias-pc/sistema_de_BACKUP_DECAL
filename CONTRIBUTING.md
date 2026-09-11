# Contribuir a BackupOffice

## Preparación

1. Clonar el repositorio y trabajar desde su raíz.
2. Crear una rama con un nombre descriptivo, por ejemplo `fix/registro-agente`.
3. Leer `docs/DEVELOPER_ONBOARDING.md`, `docs/SECURITY.md` y, para cambios de respaldo,
   `docs/BACKUP_INCREMENTAL_ARCHITECTURE.md`.

## Antes de enviar cambios

Ejecutar en Windows:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" restore .\BackupOffice.sln
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build .\BackupOffice.sln -c Release --no-restore
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test .\BackupOffice.sln -c Release --no-restore
git diff --check
git status --short
```

Incluir pruebas para cambios de comportamiento, actualizar la documentación afectada y describir
la compatibilidad con agentes existentes cuando se modifiquen contratos o rutas de la API.

## Seguridad y datos de piloto

No confirmar certificados, claves privadas, códigos de vinculación, bases SQLite, archivos de
backup, paquetes generados, logs, rutas de clientes ni datos personales. Los ejemplos de
configuración deben contener valores seguros y ficticios.

## Reglas para respaldos

- No destruir ni recrear una base SQLite existente.
- No romper el protocolo de agentes v1 ni exigir reinstalación sin versionar el contrato.
- No marcar una ejecución como correcta antes de verificar integridad y confirmar el staging.
- Mantener VHDX, VSS, chunks e incremental v2 detrás de sus flags hasta que hayan sido validados
  en laboratorio.
