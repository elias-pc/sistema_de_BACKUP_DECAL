# Lista de publicación para GitHub

## Raíz que se debe publicar

Preparar un repositorio desde:

```text
E:\USUARIO\escritorio\BackupOffice-v0.1.0-source\BackupOffice-codigo-piloto
```

No publicar la carpeta padre `BackupOffice-v0.1.0-source`: hoy contiene una raíz Git distinta,
archivos previos y esta solución como subcarpeta.

## Antes del primer commit

Desde la raíz correcta:

```powershell
git status --short
git diff --check
git status --ignored
```

Confirmar que no se añadirá ninguno de estos elementos:

- `artifacts/`, `bin/`, `obj/`, `.vs/`, resultados de pruebas o ZIP generados;
- `BackupOfficeServer.cer`, `.pfx` u otros certificados emitidos para un servidor;
- `agent.json`, `installation-info.txt`, `*.db`, `*.db-wal`, `*.db-shm` y logs;
- códigos de vinculación, tokens, IPs, usuarios reales, rutas de clientes o capturas;
- claves privadas, copias de backup y datos del disco de respaldo.

`.gitignore` cubre estos patrones, pero no protege archivos que ya hubieran sido agregados antes.
Revisar el historial Git antes de publicar: si un secreto fue confirmado alguna vez, debe eliminarse del
historial y luego rotarse.

## Contenido que sí debe incluirse

- Solución, proyectos en `src/` y pruebas en `tests/`.
- Scripts `build/` y `packaging/`.
- `README.md`, `docs/` y `.github/` si sus workflows no usan secretos.
- Una licencia y reglas de contribución antes de abrir colaboración externa.

## Estado técnico que los revisores deben conocer

- El protocolo de agentes v1 está activo y debe conservarse compatible.
- Incremental v2 está protegido por flags y desactivado por defecto.
- `LegacySnapshot` es el proveedor seguro activo.
- VHDX y VSS requieren validación independiente en laboratorio.
- SQLite se evoluciona mediante migraciones seguras y sin destruir datos.

Antes de hacer público el repositorio, definir si será privado. Mientras contenga documentación de la
infraestructura interna, debe permanecer privado.
