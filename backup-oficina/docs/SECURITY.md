# Seguridad

- El agente inicia todas las conexiones hacia el servidor.
- Los agentes se autentican con un token aleatorio diferente por dispositivo.
- El token se guarda mediante DPAPI con alcance de máquina.
- El código de vinculación se elimina de la configuración del agente después del registro.
- Las rutas administrativas del panel solo aceptan conexiones de loopback en el servidor.
- El puerto 7443 se limita al perfil privado del Firewall de Windows.
- El certificado público del servidor se instala durante el despliegue controlado del agente.
- La carpeta de configuración del agente solo permite acceso a SYSTEM y Administradores.
- El apagado se ordena únicamente después de que el servidor confirma el intento.

Antes de producción se debe rotar el código de vinculación y conservar una
copia segura del certificado del servidor.
