# Arquitectura de respaldo incremental

## Objetivo y compatibilidad

La evolución incremental convive con el flujo de snapshots existente. El protocolo actual continúa siendo la versión 1 y es el valor predeterminado para todos los agentes instalados. El protocolo incremental versión 2 se ejecuta solo si se cumplen ambas condiciones:

1. `BackupOffice:Incremental:EnableIncrementalBackup` está en `true` en el servidor.
2. El agente envía un manifiesto con `ProtocolVersion = 2`; el agente lo hace únicamente cuando `EnableIncrementalBackup` está en `true` en su configuración local.

Con los valores distribuidos por defecto ambas condiciones son falsas. Por ello los agentes actuales, el panel, las tareas programadas, el almacenamiento por fecha y el piloto no cambian de comportamiento.

## Identidad y datos persistidos

`Device` sigue identificando una PC. Las nuevas entidades no sustituyen ninguna tabla actual:

| Entidad | Función |
| --- | --- |
| `BackupSet` | Conjunto permanente para una máquina e identidad de usuario. Registra proveedor, contenedor, último backup válido y estado. |
| `BackupRun` | Ejecución FULL o incremental, sus métricas y su estado transaccional. Puede enlazarse a `BackupAttempt`. |
| `BackupFileManifestEntry` | Estado confirmado más reciente por ruta relativa/origen; incluye tamaño, fecha, hash, ubicación y eliminación lógica. |
| `BackupFileChunk` | Hashes de bloques por versión de archivo grande, limitados al mismo archivo y `BackupSet`. |

La identidad de compatibilidad para un agente v1 es `legacy-device:{DeviceId}`: es permanente y no depende solo del nombre de usuario visible. Cuando el agente entregue una identidad de perfil/SID, se podrá crear un conjunto separado por usuario dentro de la misma PC sin alterar los conjuntos ya existentes.

SQLite se evoluciona mediante `BackupDatabaseSchemaMigrator`. Registra las migraciones en `__BackupOfficeSchemaMigrations`, usa transacciones y nunca borra tablas ni registros. La primera migración agrega las tablas incrementales. La segunda agrega `StoredPath` al manifiesto si la columna no existe. Esto es necesario porque las instalaciones iniciales fueron creadas con `EnsureCreated` y carecen de historial de migraciones EF.

## Flujo FULL

```text
Orden StartBackup
  -> manifiesto v2
  -> BackupSetCoordinator crea BackupSet/BackupRun (Full)
  -> proveedor crea staging
  -> archivos se transfieren por chunks al staging
  -> SHA-256 de cada archivo
  -> commit de la versión
  -> manifiesto confirmado + BackupSet válido
```

En el FULL no existe una versión previa reutilizable. El `BackupSet` se marca `Valid` solamente al completar el commit. Una corrida incompleta no actualiza `LastSuccessfulBackupRunId`.

## Flujo incremental por archivo

```text
Manifiesto actual
  -> comparar ruta + tamaño + LastWriteTimeUtc
  -> si cambia metadato, comparar SHA-256 disponible
  -> Unchanged / New / Modified / Deleted
```

- `Unchanged`: se enlaza físicamente desde la versión confirmada anterior cuando el proveedor legado está activo. No consume espacio adicional en NTFS.
- `New` y `Modified`: se transfieren y verifican en staging.
- `Deleted`: se marca `DeletedFromSource = true`. La versión histórica no se elimina.

El manifiesto v2 actual sigue recibiendo SHA-256 desde el agente para conservar la verificación de extremo a extremo. La siguiente optimización habilitable será persistir metadatos locales en el agente y pedir hash solo a candidatos con tamaño/fecha modificados. El comparador del servidor ya admite hashes ausentes para esa evolución, pero el transporte v1 no se modifica.

## Staging, commit y recuperación

`LegacySnapshotBackupStorageProvider` publica versiones en:

```text
{StorageRoot}\Incremental\Sets\{BackupSetId}\
  _staging\{BackupRunId}\
  Versions\{BackupRunId}\
  _interrupted\{BackupRunId}\
```

El staging y la versión están en el mismo volumen. La publicación se realiza moviendo el directorio de staging a `Versions`, por lo que ninguna versión ya publicada se sobrescribe. La base de datos se confirma después de publicar correctamente el directorio.

`IncrementalBackupRecoveryService` se ejecuta al iniciar el servidor. Las corridas en `Scanning`, `Transferring`, `Verifying` o `Committing` se marcan `Interrupted`; sus archivos temporales se trasladan a `_interrupted` para diagnóstico. No se elimina ni modifica una versión `Completed`.

`BackupSetLock` evita que dos solicitudes creen operaciones activas sobre el mismo conjunto, mientras que permite operaciones de conjuntos distintos.

## Integridad y transferencia

La transferencia ya existente continúa usando fragmentos secuenciales, staging por archivo y SHA-256. Los archivos se publican solo si su hash coincide. El incremental reutiliza el mismo mecanismo de reanudación para los archivos que sí necesitan transferencia.

Toda lectura de archivo grande se hace mediante `FileStream`, buffers y `CancellationToken`. No se emplea `File.ReadAllBytes` para PST u otros archivos de respaldo.

## Archivos grandes y chunks

`FileChunkEngine` en el agente genera `BackupChunkDescriptor` mediante streaming. El valor inicial de configuración es:

- Umbral: `100 MiB`.
- Bloque: `4 MiB`.

`ChunkComparisonService` compara índice, offset, longitud y SHA-256 contra los chunks de la versión anterior del mismo manifiesto. Si cambia un bloque de un PST, solo ese descriptor queda seleccionado. Esta implementación no hace deduplicación global entre usuarios, PCs o archivos.

`EnableChunking` permanece apagado hasta completar los endpoints de transmisión selectiva por bloque y la prueba de recuperación de un PST real.

## VHDX

`IBackupStorageProvider` elimina el acoplamiento de la lógica incremental al formato de almacenamiento:

- `LegacySnapshotBackupStorageProvider`: implementación segura actual, activa por defecto.
- `VhdxBackupStorageProvider`: declarado y explícitamente bloqueado.

VHDX no se habilita todavía. Antes de activarlo en Windows Server 2012 R2 hay que verificar con un disco de prueba NTFS: disponibilidad de APIs/herramientas, permisos de la cuenta del servicio, montaje exclusivo, desmontaje, pérdida de USB y reinicio durante staging. Es preferible conservar el proveedor legado que arriesgar un montaje parcial o una recuperación no comprobada.

## VSS y PST

El cierre actual de Outlook se conserva sin cambios antes de respaldar PST. VSS todavía no se activa: debe implementarse detrás de `ISnapshotProvider` después de validar el proveedor VHDX/entorno y su fallback. El flujo será crear snapshot, escanear desde el snapshot, transferir y liberar snapshot; el fallo debe dejar el backup fallido o recurrir al método existente según configuración explícita.

## Restauración

`RestoreManager` restaura archivos confirmados mediante staging local, copia por streams, valida SHA-256 y recién entonces reemplaza el destino solicitado. Una restauración con hash inválido no publica un archivo de destino. La futura API/panel de restauración se apoyará en este servicio para archivo, carpeta, PST y conjunto completo.

## Estados y logs

Los estados de una corrida incremental son:

```text
Pending -> Scanning -> Transferring -> Verifying -> Committing -> Completed
                                                          \-> Failed / Interrupted
```

Los eventos operativos deben registrar inicio, FULL/incremental, cambios, transferencia, validación, commit, interrupción y restauración. El detalle por bloque debe limitarse a niveles de log de diagnóstico para evitar saturación.

## Activación controlada

1. Compilar y probar el paquete nuevo en laboratorio.
2. Validar una instalación de agente v2 contra el servidor con ambos flags aún en `false` (regresión v1).
3. Configurar `EnableIncrementalBackup=true` primero en un servidor de pruebas y después en un solo agente de laboratorio.
4. Ejecutar FULL, sin cambios, modificación, adición, eliminación, interrupción y restauración.
5. Mantener `StorageProvider=LegacySnapshot` hasta completar la certificación VHDX.
6. No activar `EnableChunking` ni `EnableVssSnapshots` hasta cerrar sus pruebas específicas.
