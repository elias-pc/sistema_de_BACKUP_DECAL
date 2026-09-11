# Pruebas automatizadas

## Ejecución

En Windows con .NET SDK 10, desde la raíz del proyecto:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\build\Test.ps1 -Configuration Release
```

El script restaura dependencias, compila la solución, ejecuta xUnit y genera:

- `artifacts\test-results\BackupOffice.Tests.trx`;
- `artifacts\test-results\**\coverage.cobertura.xml`.

También exige una cobertura de líneas mínima del 45 %. El límite puede elevarse
de forma explícita con `-MinimumLineCoverage` a medida que crezca la suite.

`build\Build.ps1` también ejecuta las pruebas y detiene el empaquetado si alguna
falla.

## Alcance actual

La suite utiliza SQLite en memoria, un servidor HTTP interno y carpetas
temporales. No instala servicios, no importa certificados, no modifica el
firewall y no ejecuta el apagado del equipo.

Se comprueban:

- programación y apagado desactivados por defecto;
- tokens de agentes y autenticación del heartbeat;
- alta dinámica y reingreso de equipos sin duplicados;
- restricción local de las rutas administrativas;
- límites de la programación recibida por la API;
- creación dinámica de intentos por equipo activo;
- segundo intento único y retrasado;
- apagado únicamente después de un intento confirmado y con la opción activa;
- rechazo de rutas de manifiesto inseguras;
- orden y tamaño de fragmentos;
- publicación de archivos solo después de validar SHA-256.

## Hallazgos corregidos al crear la suite

1. SQLite no podía traducir comparaciones de `DateTimeOffset`, por lo que el
   coordinador fallaba antes de procesar vencimientos, reintentos o apagados.
   Las fechas ahora se persisten como ticks UTC comparables.
2. Los nombres de máquinas se comparaban distinguiendo mayúsculas, lo que podía
   duplicar una PC al volver a registrarse. La identidad ahora usa colación
   `NOCASE` y normalización de entrada.
3. La API aceptaba días, horas y límites de programación que el panel rechazaba.
   La validación del servidor ahora aplica los mismos rangos de seguridad.
4. La validación SHA-256 mantenía abierto el archivo temporal al intentar
   moverlo, operación que falla en Windows. El flujo se cierra antes de publicar
   el archivo verificado.

Las pruebas sobre instalación real, certificado HTTPS, servicio de Windows,
Outlook y disco externo continúan formando parte del piloto manual porque
requieren un Windows Server y una PC aislada.
