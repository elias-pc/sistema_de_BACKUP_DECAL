# Reporte de implementación piloto — 2026-09-09

## Resumen ejecutivo

Se compiló, adaptó e instaló correctamente el piloto de BackupOffice en un
servidor Windows Server 2012 R2 y una PC Windows 10 piloto. La PC piloto quedó
registrada, conectada durante más de 15 minutos y visible en el panel del
servidor.

La programación, los respaldos automáticos y el apagado automático permanecen
**desactivados**. Aún no se ha validado un respaldo manual completo ni se ha
desplegado el agente en más PCs.

## Estado comprobado

| Componente | Estado | Evidencia |
|---|---|---|
| Servicio del servidor | Operativo | `BackupOfficeServer` responde `status: ok` en `/api/v1/health`. |
| HTTPS del servidor | Operativo | Puerto TCP 7443 accesible y certificado público confiable desde la PC piloto. |
| Panel WPF | Operativo | Panel abierto y PC piloto visible. |
| Servicio agente | Operativo | `BackupOfficeAgent` quedó en estado `Running`. |
| Registro dinámico | Operativo | Agente registrado y heartbeat sostenido por más de 15 minutos. |
| Certificado | Operativo | Certificado público importado en la PC piloto; se comprueba su huella. |
| Programación/apagado | Desactivados | Se mantuvieron los valores seguros del piloto. |
| Respaldo de Escritorio/PST | Pendiente | Debe probarse manualmente primero sobre la PC piloto. |

## Paquetes validados

Ruta de salida:

`artifacts\packages`

| Archivo | SHA-256 |
|---|---|
| `BackupOffice-Server-Pilot.zip` | `5A456D830E2F61E9913F25E6E48988351F422C69EBE7743A3D2EB3E07B0C16BA` |
| `BackupOffice-Agent-Pilot.zip` | `CA80EDD487D5789D84D90F89DE84CF36251060A4DB240C4810D3766F161673EA` |

Antes de desplegar en otra PC, verificar el agente con:

```powershell
Get-FileHash .\BackupOffice-Agent-Pilot.zip -Algorithm SHA256
```

## Errores observados y resolución

| Síntoma observado | Causa identificada | Corrección aplicada | Resultado |
|---|---|---|---|
| `Install-Server.ps1` no se reconocía. | El comando se ejecutó desde una carpeta distinta a la carpeta extraída. | Se documentó el uso de ruta completa o cambio de directorio. | Resuelto. |
| Scripts bloqueados por directiva de ejecución. | Política de PowerShell local. | Uso temporal de `Set-ExecutionPolicy -Scope Process Bypass`. | Resuelto; no cambia la directiva permanente. |
| Falta de parámetros en scripts de Server 2012 R2. | Diferencias entre PowerShell 4 y versiones más modernas. | Se reemplazó sintaxis no compatible y se validaron los cmdlets disponibles. | Resuelto. |
| `New-SelfSignedCertificate` rechazaba parámetros. | Server 2012 R2 no admite algunos parámetros recientes. | Instalador adaptado para detectar parámetros disponibles y crear el certificado compatible. | Resuelto. |
| Servicio servidor no arrancaba; módulo `i-ms-win-crt-runtime-l1-1-0.dll`, código `c0000135`. | Faltaba Universal C Runtime (UCRT) de Windows. | Se instaló UCRT y se añadió verificación previa de KB2999226/KB2919355 mediante presencia de DLLs. | Resuelto. |
| Kestrel no encontraba el certificado por sujeto `CN=...`. | El archivo de configuración usaba el sujeto completo en lugar del nombre simple requerido por Kestrel. | El instalador guarda el nombre simple del certificado. | Resuelto. |
| Prueba de escucha 7443 fallaba en Server 2012 R2 aunque el servicio funcionaba. | `Get-NetTCPConnection` devolvía información no fiable en ese entorno. | Diagnóstico de servidor adaptado a `netstat.exe`. | Resuelto. |
| Prerrequisitos indicaban Visual C++ presente aunque faltaba UCRT. | Se comprobaba solo el registro del redistribuible. | Se añadió comprobación de `ucrtbase.dll` y `api-ms-win-crt-runtime-l1-1-0.dll`. | Resuelto. |
| Instalador de agente vencía el tiempo HTTPS mientras `curl` obtenía `HTTP 200`. | La pila de PowerShell/.NET elegía una ruta IPv6 no utilizable o proxy; el servidor también anuncia IPv6 local. | El instalador usa `curl.exe` con `--ipv4 --noproxy`, sin omitir la validación del certificado. | Resuelto en PC piloto. |
| Servicio agente se detenía con `XmlException: Carácter inesperado 'ï'`. | `agent.json` se escribió con marca UTF-8 BOM, incompatible con el lector `DataContractJsonSerializer`. | El instalador escribe UTF-8 sin BOM y el agente admite configuraciones previas con BOM. | Resuelto. |
| Agente inició pero no se registró en 60 segundos; logs con `401 Unauthorized`. | El código de vinculación usado no coincidía con el código vigente del servidor. | Se generó un código nuevo, se reinició el servicio servidor y se reinstaló el agente con el valor correcto. | Resuelto. |
| `Test-Agent.ps1` no se reconocía. | Se ejecutó desde `C:\Windows\System32`. | Usar ruta completa o ejecutarlo desde la carpeta extraída del paquete. | Resuelto. |

## Mejoras implementadas durante el piloto

### Compatibilidad del servidor

- Compatibilidad con Windows Server 2012 R2 y PowerShell 4.
- Validación de Visual C++ Redistributable x64 y Universal C Runtime antes de
  instalar.
- Certificado autocreado compatible con los cmdlets disponibles en Server 2012
  R2.
- Diagnósticos de red y puerto compatibles con esa versión de Windows.

### Conectividad y seguridad del agente

- Comprobación de instalación HTTPS por IPv4, sin proxy, con `curl.exe` y
  validación normal del certificado.
- El servicio agente resuelve una IPv4 del nombre del servidor al iniciar y
  deshabilita el proxy en `HttpClient`.
- La huella del certificado público se guarda en la configuración del agente;
  se rechazan certificados diferentes y errores de cadena.
- El token de agente permanece protegido mediante DPAPI de máquina.
- Se elimina el código de vinculación de la configuración del agente una vez
  realizado el registro exitoso.
- La configuración local del agente mantiene ACL para SYSTEM y
  Administradores.

### Fiabilidad de configuración

- `agent.json` se escribe sin BOM UTF-8.
- El lector del agente admite de forma segura los archivos ya creados con BOM.
- Se añadieron pruebas estáticas para vigilar compatibilidad de empaquetado,
  uso de IPv4, ausencia de proxy, huella del certificado y codificación.

## Pruebas ejecutadas

| Prueba | Resultado |
|---|---|
| Compilación Release de la solución | Correcta, 0 advertencias y 0 errores. |
| Pruebas automatizadas | 19/19 correctas. |
| Prerrequisitos de servidor Server 2012 R2 | Correctos después de instalar los componentes requeridos. |
| Salud local del servidor | `/api/v1/health` devolvió `status: ok`. |
| Conexión desde la PC piloto | TCP 7443 y HTTPS correctos; `curl` devolvió `HTTP 200`. |
| Instalación de agente | Correcta tras correcciones de HTTPS y codificación. |
| Diagnóstico postinstalación | `Prueba del agente CORRECTA`. |
| Heartbeat | PC conectada durante más de 15 minutos y visible en panel. |

## Requisitos para las dos PCs piloto adicionales

1. Windows 10/11 de 64 bits, con .NET Framework 4.8 o posterior.
2. Cuenta de administrador local para instalar el agente.
3. Perfil de usuario local existente, por ejemplo `C:\Users\usuario`.
   El instalador actual no admite el formato `DOMINIO\usuario`.
4. Conectividad al nombre del servidor de respaldo por TCP 7443.
5. Copia del paquete de agente cuya suma SHA-256 coincida con este reporte.
6. Copia de `BackupOfficeServer.cer`; nunca usar ni distribuir una clave
   privada/PFX.
7. Código de vinculación vigente, tratado como secreto.
8. Outlook cerrado durante la primera validación si se detectará PST.

Para el despliegue de tres PCs, usar un código nuevo para las dos PCs restantes
y rotarlo nuevamente después de completar los registros. No enviar el código
por correo, chats grupales o capturas de pantalla.

## Riesgos conocidos y recomendaciones

| Riesgo | Mitigación actual | Acción posterior recomendada |
|---|---|---|
| Cambio de IPv4 por DHCP | El agente resuelve el nombre del servidor cada vez que inicia. | Mantener DNS interno correcto; una reserva DHCP es conveniente, pero no es requisito del piloto. |
| IPv6 local no enrutable | Instalación y comunicación del agente prefieren IPv4. | Revisar DNS/red si se pretende utilizar IPv6 en producción. |
| PST en rutas personalizadas | Se buscan las rutas comunes de Outlook. | Añadir detección configurable de PST antes del despliegue general. |
| Perfil de dominio/redirigido | El instalador actual asume perfil local. | Ampliar soporte de perfiles de dominio y carpetas redirigidas antes de producción. |
| Outlook con trabajo sin guardar | Se intenta cierre normal y después forzado. | Mantener el aviso a usuarios y validar el flujo con una prueba manual controlada. |
| Renovación del certificado | El agente fija la huella del certificado actual. | Planificar actualización/reinstalación de agentes cuando cambie el certificado. |
| Códigos de vinculación expuestos | Se rotaron al detectar capturas. | Generar un código temporal por lote y rotarlo inmediatamente después. |

## Próximos pasos recomendados

1. Instalar el paquete de agente actual en dos PCs adicionales, una por una,
   verificando el panel después de cada instalación.
2. Mantener las tres PCs conectadas durante al menos 15 minutos.
3. Confirmar en el panel la detección de Escritorio, PST y estado de Outlook.
4. Ejecutar un respaldo manual controlado solo de la PC piloto original.
5. Verificar archivos, manifiesto, SHA-256, reanudación y registro de intento
   antes de habilitar cualquier programación.
6. Mantener apagado automático desactivado hasta que el respaldo manual y el
   segundo intento estén comprobados.

## Reversión

Para retirar un agente y conservar su configuración y logs:

```powershell
.\Uninstall-Agent.ps1
```

Para eliminar además configuración y logs locales:

```powershell
.\Uninstall-Agent.ps1 -RemoveConfiguration
```

El certificado público permanece en el almacén de confianza para evitar
eliminar accidentalmente un certificado compartido.
