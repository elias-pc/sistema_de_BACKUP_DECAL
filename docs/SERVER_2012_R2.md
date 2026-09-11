# Servidor piloto en Windows Server 2012 R2

El paquete piloto admite Windows Server 2012 R2 de 64 bits. Mantiene el mismo
servicio HTTPS, panel WPF, almacenamiento SQLite y cantidad dinámica de PCs.
La programación y el apagado automático permanecen desactivados por defecto.

## Requisitos

1. Windows Server 2012 R2 x64 actualizado.
2. PowerShell 4.0 o superior (incluido en el sistema).
3. Microsoft Visual C++ Redistributable 2015-2019 x64 instalado.
4. Universal C Runtime de Windows instalado. En Server 2012 R2 se instala
   mediante la actualización Microsoft KB2999226; esta requiere antes la
   actualización KB2919355. Instalarlo desde Windows Update y reiniciar.
4. Una unidad NTFS con espacio suficiente para las copias. La unidad `F:` de
   18 MB solo sirve para comprobar instalación y conectividad; no debe usarse
   para una copia real ni para activar programación.

## Validación antes de instalar

Después de extraer el ZIP actualizado, abrir PowerShell como administrador en
la carpeta extraída y ejecutar:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Test-ServerPrerequisites.ps1 -PackageRoot . -StorageRoot "F:\Backups_Oficina"
```

El comando es de solo lectura y no crea servicios, certificados, reglas de
firewall ni carpetas. Debe terminar con `Prerrequisitos del servidor CORRECTOS`.
Si informa que falta Visual C++, instalar primero el redistribuible x64. Si
informa que falta Universal C Runtime, instalar KB2999226 mediante Windows
Update (incluida su KB2919355 previa) y reiniciar. Después, volver a ejecutar la
validación.

## Instalación del piloto

Solo después de superar la validación previa y contar con autorización para
crear el servicio, certificado y regla de firewall:

```powershell
.\Install-Server.ps1 -PackageRoot . -StorageRoot "F:\Backups_Oficina"
```

El instalador vuelve a ejecutar automáticamente la validación previa antes de
modificar el servidor.

## Limitación del piloto

Windows Server 2012 R2 está fuera de soporte del sistema operativo. Para
producción se recomienda migrar a una versión de Windows Server vigente. Este
piloto debe validar conectividad e instalación; no se deben habilitar tareas
programadas ni apagado automático mientras el almacenamiento sea `F:`.
