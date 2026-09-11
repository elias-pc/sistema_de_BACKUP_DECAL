# Plan de implementación: respaldo incremental seguro

## Estado de la auditoría

Fecha de auditoría: 2026-09-09.

BackupOffice es una solución cliente-servidor ya operativa. La solución contiene los siguientes proyectos:

| Proyecto | Tecnología | Responsabilidad actual |
| --- | --- | --- |
| `BackupOffice.Contracts` | .NET Standard 2.0 | Contratos HTTP compartidos entre agente, servidor y panel. |
| `BackupOffice.Agent.Service` | .NET Framework 4.8, Windows Service | Vinculación, heartbeat, órdenes, escaneo de Escritorio/PST y transferencia. |
| `BackupOffice.Agent.Tray` | .NET Framework 4.8, WPF | Recordatorios visibles para el usuario. |
| `BackupOffice.Server.Service` | .NET 10, ASP.NET Core, Windows Service | API HTTPS, coordinación, SQLite y almacenamiento de respaldos. |
| `BackupOffice.Server.Desktop` | .NET 10, WPF | Panel local de equipos, agenda, historial y alertas. |
| `BackupOffice.Server.Service.Tests` | xUnit | Pruebas de API, agenda, almacenamiento y empaquetado. |

La compilación inicial se realizó correctamente, sin advertencias ni errores. Las 19 pruebas existentes pasaron.

## Arquitectura que se conservará

El flujo vigente es el siguiente:

1. El panel crea un `BackupJob` manual o la programación semanal lo crea.
2. `JobDispatcherWorker` crea o entrega una orden `StartBackup` al agente para cada equipo activo.
3. `AgentWorker` cierra Outlook mediante el mecanismo actual, busca el Escritorio y los PST configurados y construye un manifiesto.
4. El agente envía el manifiesto a `POST /api/v1/agents/{deviceId}/attempts/{attemptId}/manifest`.
5. `SnapshotStorageService` registra `BackupFileRecord` y determina si un archivo exacto se puede reutilizar.
6. Los archivos no reutilizables se transfieren al servidor por fragmentos secuenciales de 8 MiB.
7. Cada archivo se recibe primero en `StorageRoot/_Temporary/{attempt}/...part`, se valida con SHA-256 y recién después se publica en el destino.
8. Al terminar, el agente solicita completar el intento y el servidor marca `BackupAttempt` como `Succeeded` únicamente si todos los archivos tienen estado `Complete`.

El servidor conserva hoy los datos en rutas como:

```text
{StorageRoot}\Snapshots\{fecha}\{usuario}-{equipo}\Escritorio\...
{StorageRoot}\Snapshots\{fecha}\{usuario}-{equipo}\Outlook_PST\...
```

No existe un archivo `.bak` propio ni compresión previa. Los archivos se almacenan en su formato original. Cuando un archivo tiene la misma ruta relativa, tamaño y SHA-256 que uno anterior del mismo equipo, el servidor intenta reutilizarlo mediante un enlace físico NTFS. Esto ya evita volver a almacenar bytes idénticos, pero cada ejecución aún calcula SHA-256 de todos los archivos en el agente y crea una vista por fecha.

## Componentes existentes que se reutilizarán

| Necesidad | Implementación existente | Decisión |
| --- | --- | --- |
| Identidad de PC | `Device` y `DeviceId` | Se conserva. Será la relación de máquina de un conjunto de respaldo. |
| Ejecución e historial | `BackupJob`, `BackupAttempt`, `BackupFileRecord` | Se conservan y se extenderán, sin borrar su historial actual. |
| Coordinación | `ScheduleWorker` y `JobDispatcherWorker` | Se conserva. La selección del flujo incremental será transparente para ambos. |
| Escaneo | `AgentWorker.BuildLocalFileList` | Se extraerá gradualmente a servicios de escaneo/detección, preservando las rutas actuales. |
| PST/Outlook | `CloseOutlookAsync` | Se conserva. VSS será complemento optativo, no sustituto. |
| Transferencia | `JsonHttpClient`, API de manifiesto y fragmentos | Se conserva el protocolo v1 y se agregan campos/endpoints compatibles solo cuando sean necesarios. |
| Integridad | SHA-256 al completar el archivo | Se conserva y se reutiliza para commits y restauración. |
| Staging | Archivos `.part` en `_Temporary` | Se generaliza a staging de ejecución/contenedor. |
| Reutilización | `SnapshotStorageService` y enlaces físicos NTFS | Se conserva como backend legado y referencia funcional. |
| SQLite | `BackupDbContext` con EF Core SQLite | Se conserva; se agregará evolución segura del esquema. |
| Panel | `ServerApiClient` y `MainWindow` | Se extiende en lugar de rediseñarse. |

## Hallazgos y limitaciones actuales

1. El agente calcula SHA-256 de todos los archivos antes de cada manifiesto, incluidos los PST grandes. Esto garantiza exactitud, pero no es la detección rápida requerida.
2. La reutilización actual se decide en el servidor usando ruta, tamaño y hash. No hay un manifiesto persistente por conjunto de respaldo que represente eliminaciones o el último estado confirmado.
3. `BackupAttempt` y `BackupFileRecord` ya son un buen historial de ejecuciones, pero no modelan explícitamente `BackupSet`, usuario permanente, versión ni estado de commit.
4. El usuario se identifica por nombre visible (`WindowsUser`). Se añadirá una identidad estable opcional del perfil/SID, con una clave compatible para agentes anteriores.
5. El almacenamiento actual mantiene snapshots por fecha. Es seguro por archivo, pero no es todavía un único contenedor por usuario.
6. Los fragmentos actuales permiten reanudar una transferencia completa, no comparar bloques para transmitir solo los bloques modificados de un archivo grande.
7. Existe staging por archivo. Falta un commit transaccional de nivel de conjunto de respaldo y una recuperación de ejecuciones interrumpidas al iniciar el servidor.
8. SQLite se inicializa con `Database.EnsureCreatedAsync()` y no hay migraciones EF. No se debe cambiar directamente a `Migrate()` sobre una base ya creada: se implementará primero una transición que detecte de forma no destructiva el esquema existente y registre una línea base validada antes de aplicar migraciones futuras.
9. El panel muestra equipos, trabajos y alertas, pero no métricas de incremental, conjunto, integridad o tamaño lógico/físico.

## Compatibilidad de VHDX: evaluación previa obligatoria

La implementación VHDX se mantendrá detrás de `IBackupStorageProvider`. No se habilitará de forma predeterminada hasta superar la validación en el servidor objetivo.

Windows Server 2012 R2 puede trabajar con VHDX, pero la automatización segura depende de que estén disponibles las herramientas de administración de Hyper-V o APIs de virtual disk, que la cuenta del servicio tenga privilegios administrativos para adjuntar y desmontar discos y que el disco de destino sea NTFS y permanezca conectado. Un USB desconectado, una letra de unidad variable o un apagado mientras el disco está adjunto son riesgos reales.

Antes de activar VHDX se verificará, en una máquina de prueba y nunca en producción:

1. Soporte de VHDX y comandos/API disponibles.
2. Privilegios de la cuenta que ejecuta `BackupOfficeServer`.
3. Creación de VHDX dinámico en el disco de respaldo NTFS.
4. Adjuntar, crear formato NTFS, escribir, desmontar y volver a adjuntar.
5. Recuperación después de detener el servicio o reiniciar durante staging.
6. Comportamiento al retirar el USB y disponibilidad de espacio.

Mientras esa validación no se complete, el proveedor legado de snapshots seguirá siendo el predeterminado. La abstracción permitirá incorporar `VhdxBackupStorageProvider` sin acoplar la lógica de manifiestos al formato físico.

## Diseño incremental propuesto

### Identidad y conjunto

Se agregará un `BackupSet` asociado a una máquina y a una identidad de usuario estable. Tendrá identificador, contenedor/proveedor, estado, fechas de creación y último respaldo confirmado. El nombre visible del usuario será solo una etiqueta; no será la única clave.

Para agentes nuevos se enviará la identidad del perfil de Windows cuando pueda obtenerse de forma segura. Para agentes v1, el servidor generará una clave de compatibilidad determinista a partir de `DeviceId` y usuario configurado. Esto evita obligar a reinstalar agentes existentes.

### Manifiesto y detección

El manifiesto confirmado conservará por archivo: conjunto, ruta relativa, origen, tamaño, fecha UTC, atributos, hash bajo demanda, último backup confirmado y marca `DeletedFromSource`.

La primera comparación será ruta + tamaño + fecha de modificación. Solo se calculará SHA-256 si el archivo es nuevo o candidato a modificación, si se pide una verificación de integridad o si la política así lo exige. No se leerán PST completos sin necesidad.

Los resultados serán `Unchanged`, `New`, `Modified` y `Deleted`. Las eliminaciones se registrarán lógicamente; no eliminarán automáticamente la versión histórica.

### Full, incremental y consistencia

Un `BackupSet` sin versión válida ejecutará un FULL. Después, solo se transferirán nuevos o modificados. Un intento tendrá estados claros: `Pending`, `Scanning`, `Transferring`, `Verifying`, `Committing`, `Completed`, `Failed` e `Interrupted`.

La publicación será de dos niveles:

1. staging de archivo/contenedor;
2. verificación de tamaño y hash;
3. commit atómico del manifiesto y de la versión;
4. actualización de `LastSuccessfulBackupAt`.

Un fallo de red, apagado o disco ausente deja el intento como fallido/interrumpido y preserva la última versión confirmada.

### Archivos grandes

Se añadirá un motor de chunks para archivos a partir de un umbral configurable, inicialmente 100 MiB. El tamaño inicial será 4 MiB, también configurable. Guardará por archivo y por versión `ChunkIndex`, offset, longitud y SHA-256. La primera entrega no hará deduplicación global: comparará bloques solo contra la versión anterior del mismo archivo y conjunto.

Los archivos bajo el umbral se envían completos cuando cambien. Los PST continúan usando el cierre actual de Outlook y, cuando se active chunking, usarán bloques sin cargar el archivo completo en memoria.

### VSS

La lectura desde VSS se encapsulará en `ISnapshotProvider`. `VssSnapshotProvider` solo se activará cuando el host lo soporte y la configuración lo permita. Si falla, el comportamiento será explícito y configurable: abortar el backup o continuar sin VSS usando el mecanismo existente. Nunca se ocultará el fallo ni se eliminará el cierre de Outlook actual.

### Restauración

Se añadirá una capa `RestoreManager` que use las versiones confirmadas y el proveedor de almacenamiento para restaurar archivo, carpeta, PST o conjunto completo. Cada restauración validará SHA-256 cuando exista el hash registrado.

## Configuración y flags

Las funciones nuevas se configurarán sin valores hardcodeados y permanecerán desactivadas inicialmente:

```json
"BackupOffice": {
  "Incremental": {
    "EnableIncrementalBackup": false,
    "EnableVhdxStorage": false,
    "EnableChunking": false,
    "EnableVssSnapshots": false,
    "IntegrityCheckEnabled": true,
    "ChunkSizeBytes": 4194304,
    "ChunkingThresholdBytes": 104857600,
    "StorageProvider": "LegacySnapshot"
  }
}
```

Esto permite desplegar el código sin cambiar el comportamiento del piloto y habilitar funciones de forma controlada por entorno.

## Plan de entrega incremental

### A. Auditoría y línea base — completada

- Inventario de solución, flujo, pruebas, configuraciones y almacenamiento.
- Compilación y pruebas iniciales correctas.
- Este documento preserva las decisiones y riesgos encontrados.

### B. Modelo y migración segura

- Crear entidades de conjunto, corrida, manifiesto y chunks solo donde no exista equivalente.
- Reutilizar `BackupAttempt` como historial operativo y enlazarlo al nuevo conjunto de forma opcional.
- Crear una estrategia de línea base para SQLite existente antes de usar migraciones.
- Añadir pruebas de evolución de esquema que aseguren que no se borren registros existentes.

### C. Detección incremental por archivo

- Extraer comparador de manifiestos y contratos internos.
- Usar tamaño/fecha/ruta primero; solicitar hash únicamente para elementos candidatos.
- Registrar eliminaciones lógicas y reutilizar el `SnapshotStorageService` existente detrás de un proveedor legado.
- Añadir pruebas FULL, sin cambios, archivo modificado, archivo nuevo y eliminado.

### D. Full e incremental con commit de conjunto

- Incorporar estados de corrida, bloqueo por conjunto y recuperación de staging.
- Mantener el endpoint y protocolo v1 funcionales; los datos incrementales serán aditivos/versionados.
- Confirmar solo después de integridad y commit.

### E. Abstracción de almacenamiento

- Definir `IBackupStorageProvider` y una implementación adaptadora para snapshots existentes.
- Añadir bloqueo por `BackupSetId` para impedir dos escrituras simultáneas del mismo conjunto.
- Conservar aislamiento entre usuarios para operaciones paralelas.

### F. VHDX, sujeto a prueba de compatibilidad

- Crear el proveedor VHDX, staging y montaje exclusivo.
- No habilitarlo por configuración ni reemplazar el proveedor legado hasta tener pruebas de recuperación en Windows Server 2012 R2.

### G. Chunks incrementales

- Persistir hashes de bloques solo para archivos por encima del umbral.
- Transmitir bloques modificados usando streams y `CancellationToken`.
- Comprobar reanudación, alteración de bloque y fallo de red.

### H. VSS y restauración

- Encapsular VSS, añadir fallback auditable y preservar el manejo de Outlook.
- Crear restauración sobre versiones confirmadas con verificación de integridad.

### I. Panel y operación

- Extender contratos y panel con estado, último backup, tipo, analizado, modificado, transferido, ahorro, contenedor e integridad.
- Añadir logs estructurados y niveles para no saturar eventos por bloque.

## Matriz mínima de pruebas

Se implementarán pruebas automáticas para:

1. FULL inicial.
2. Incremental sin cambios.
3. Modificación de Excel.
4. Archivo nuevo.
5. Archivo eliminado marcado y restaurable.
6. PST grande con solo bloques modificados.
7. Interrupción de red.
8. Desconexión del almacenamiento.
9. Reinicio con staging incompleto.
10. Restauración de versión anterior con SHA-256 correcto.

Las pruebas se ampliarán por fase y se ejecutarán junto con la regresión existente antes de continuar a una fase más sensible.

## Garantías de compatibilidad

- No se cambiarán nombres de proyectos, namespaces, rutas ni contratos existentes de forma incompatible.
- No se eliminarán `Device`, `BackupJob`, `BackupAttempt`, `BackupFileRecord`, agenda, comandos, instaladores ni el panel actual.
- No se llamará `EnsureDeleted()` ni se recreará automáticamente la base SQLite.
- No se habilitarán VHDX, VSS ni chunks en el piloto sin flags explícitos.
- Un agente instalado actual continuará usando el flujo v1 y el proveedor legado.
- El último backup confirmado seguirá siendo restaurable si una ejecución nueva falla.
