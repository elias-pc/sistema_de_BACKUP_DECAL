# Prueba piloto de instalación y conectividad

Esta prueba usa Windows Server 2019 o Windows Server 2012 R2 de 64 bits y una
sola PC Windows 10 Pro 22H2. No se debe desplegar el agente en las otras siete
máquinas hasta completar todos los criterios de éxito.

## 1. Crear los paquetes

En una máquina Windows con .NET SDK 10, abrir PowerShell en la raíz del proyecto:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\build\Build.ps1 -Configuration Release
```

El resultado necesario está en `artifacts\packages`:

- `BackupOffice-Server-Pilot.zip`
- `BackupOffice-Agent-Pilot.zip`
- `BackupOffice-Pilot-SHA256.txt`

El servidor y el panel son autocontenidos. La PC cliente usa .NET Framework 4.8,
incluido en Windows 10 Pro 22H2.

## 2. Preparar el servidor

1. Conectar el disco externo de 1 TB. En Server 2012 R2 debe estar instalado
   Microsoft Visual C++ Redistributable 2015-2019 x64.
2. Abrir PowerShell como administrador y ejecutar `Get-Volume`.
3. Confirmar la letra de la unidad y que `FileSystem` sea `NTFS`.
4. Extraer `BackupOffice-Server-Pilot.zip` en una carpeta local.
5. Desde la carpeta extraída, ejecutar primero la comprobación de solo lectura,
   sustituyendo `E:` por la letra real del disco:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Test-ServerPrerequisites.ps1 -PackageRoot . -StorageRoot "E:\Backups_Oficina"
```

6. Solo si termina correctamente, ejecutar la instalación:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Install-Server.ps1 -PackageRoot . -StorageRoot "E:\Backups_Oficina"
```

El instalador crea el servicio, la API HTTPS, la regla de firewall privada, el
certificado, la base SQLite y el acceso directo al panel. Al finalizar muestra:

- URL del servidor;
- código de vinculación;
- ruta del certificado público;
- ruta del archivo protegido `installation-info.txt`.

Ejecutar nuevamente la prueba cuando sea necesario:

```powershell
.\Test-Server.ps1
```

No continuar si alguna línea aparece como `[ERROR]`.

## 3. Comprobar la red desde una PC cliente

Antes de instalar el agente, abrir PowerShell en la PC piloto:

```powershell
Test-NetConnection -ComputerName NOMBRE-SERVIDOR -Port 7443
```

`TcpTestSucceeded` debe ser `True`. Si es `False`, comprobar que ambas máquinas
estén en la red privada, que el nombre del servidor resuelva y que la regla
`BackupOffice HTTPS` esté habilitada en el servidor.

## 4. Instalar una PC piloto

1. Extraer `BackupOffice-Agent-Pilot.zip` en una carpeta local.
2. Copiar a esa carpeta `BackupOfficeServer.cer`, obtenido del servidor.
3. Cerrar Outlook para la prueba inicial.
4. Abrir PowerShell como administrador en la carpeta extraída.
5. Ejecutar, usando la URL, el código y el usuario reales:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Install-Agent.ps1 `
  -PackageRoot . `
  -ServerUrl "https://NOMBRE-SERVIDOR:7443" `
  -EnrollmentCode "CODIGO-DE-VINCULACION" `
  -CertificatePath ".\BackupOfficeServer.cer" `
  -WindowsUser "usuario1" `
  -DisplayName "PC usuario1"
```

El instalador primero valida TCP, HTTPS y el certificado. Luego crea el servicio
y espera hasta 60 segundos para confirmar el registro. También puede repetirse
el diagnóstico manual:

```powershell
.\Test-Agent.ps1
```

## 5. Verificar en el panel

Abrir `BackupOffice - Panel` en el escritorio del servidor y comprobar:

1. La API aparece conectada.
2. La PC piloto aparece en Equipos en un máximo de 90 segundos.
3. Escritorio y PST aparecen encontrados.
4. El último heartbeat continúa actualizándose.
5. La cantidad de equipos puede ser menor o mayor que ocho sin cambiar el
   instalador ni el panel.

La instalación inicial deja desactivadas la programación y la opción de apagado.
Mantenerlas así durante esta prueba de conectividad. No iniciar todavía el
respaldo semanal de las ocho PCs.

## 6. Criterios de éxito

- `Test-Server.ps1` termina con `Prueba del servidor CORRECTA`.
- `Test-Agent.ps1` termina con `Prueba del agente CORRECTA`.
- El servicio `BackupOfficeServer` está en ejecución y automático.
- El servicio `BackupOfficeAgent` está en ejecución y automático.
- La PC piloto permanece conectada durante al menos 10 minutos.
- El panel detecta correctamente Escritorio, PST y el estado de Outlook.
- Reiniciar la PC piloto no rompe el registro ni crea un equipo duplicado.
- No se apaga ninguna máquina durante la validación de conectividad.

## 7. Diagnóstico rápido

Logs del agente:

```text
C:\ProgramData\BackupOffice\Agent\Logs
```

Configuración protegida del agente:

```text
C:\ProgramData\BackupOffice\Agent\agent.json
```

Datos del servidor:

```text
C:\ProgramData\BackupOffice
```

## 8. Reversión

Para retirar solamente los programas y conservar configuración y logs:

```powershell
.\Uninstall-Agent.ps1
.\Uninstall-Server.ps1
```

Para eliminar también la configuración local se puede agregar
`-RemoveConfiguration`. El desinstalador del servidor nunca elimina la carpeta
de respaldos del disco externo. El certificado importado en la PC cliente se
conserva para evitar quitar accidentalmente un certificado compartido.
