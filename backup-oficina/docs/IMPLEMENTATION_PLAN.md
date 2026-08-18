# Plan de implementación

## Fase 1: núcleo — implementada en código fuente

- Contratos versionados de la API.
- Registro dinámico de agentes.
- Heartbeat y preparación.
- Cola persistente de órdenes.
- Programación semanal editable.
- Panel inicial de estado.

## Fase 2: respaldo — implementada en código fuente

- Detección de Escritorio, OneDrive y PST.
- Cierre normal y forzado de Outlook.
- Manifiesto local de archivos.
- Transferencia HTTPS por fragmentos.
- Reanudación después de interrupciones.
- Validación SHA-256.

## Fase 3: almacenamiento — implementación inicial

- Carpetas por fecha y usuario.
- Reutilización mediante enlaces físicos NTFS.
- Espacio disponible y alertas.
- Segundo intento y apagado confirmado.

## Fase 4: entrega — pendiente de compilación y prueba en Windows

- Informes HTML/CSV.
- Correo SMTP configurable.
- Instaladores de servidor y agente.
- Pruebas en Windows Server 2019 y Windows 10 Pro 22H2.
