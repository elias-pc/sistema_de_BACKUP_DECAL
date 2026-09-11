# Plan de implementación

## Fase 1: núcleo — implementada en código fuente

- Contratos versionados de la API.
- Registro dinámico de agentes.
- Heartbeat y preparación.
- Cola persistente de órdenes.
- Programación semanal editable.
- Panel de escritorio con Resumen, Equipos, Programación, Historial,
  Alertas y Configuración.
- Activación dinámica de equipos, órdenes administrativas y actualización
  automática cada 15 segundos.
- Edición y validación del horario semanal desde el panel.
- Consulta de historial y confirmación de alertas desde el panel.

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

## Fase 4: entrega — compilación lista, piloto pendiente

- Informes HTML/CSV.
- Correo SMTP configurable.
- Paquetes piloto de servidor y agente con pruebas y reversión: compilados y
  verificados en Windows.
- Suite automatizada para seguridad por defecto, API, programación dinámica,
  reintentos, apagado confirmado y almacenamiento SHA-256: implementada.
- Instaladores MSI/EXE definitivos: posteriores a la prueba piloto.
- Pruebas en Windows Server 2019 y Windows 10 Pro 22H2.
