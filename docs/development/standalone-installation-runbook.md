# App Publisher — guía operacional Standalone (instalación inicial)

Estado: **Standalone integrado a main; autenticación dual en PR nuevo**. Estas instrucciones describen una instalación real sobre Windows/IIS; ejecutar únicamente en un host propio, autorizado y preparado. No confundir el E2E sintético con una validación en los servidores de Serviu.

## 1. Preparar el host

Se requiere Windows x64 con consola elevada y una política de ejecución de PowerShell que permita ejecutar scripts locales propios, IIS con herramientas de administración, .NET SDK y runtime ASP.NET Core 10, y **AspNetCoreModuleV2 registrado en `system.webServer/globalModules`** (no solamente un DLL en disco). El Hosting Bundle debe estar instalado luego de IIS, o reparado. El volumen debe ser local y fijo; la ruta `--root` debe existir, no ser un enlace y no superponerse con otra aplicación de IIS. Las subcarpetas derivadas de cada participante **no deben existir**.

La Composition debe tener sus tags y gitlinks consistentes. Para repositorios privados puede usarse `--github-token-stdin --nuget-credentials-stdin GitHub` con credenciales ya disponibles en Git Credential Manager; no pegar contraseñas o tokens en comandos ni en los archivos de diagnóstico.

Ejemplo de preparación de **una ruta nueva no utilizada**, bajo autorización del administrador:

```powershell
New-Item -ItemType Directory -Path 'D:\Serviu\Publishing' -Force
```

El ejemplo de ruta es ilustrativo y **no debe ejecutarse sin comprobar primero que pertenece al operador**.

## 2. Credenciales explícitas y efímeras

Standalone exige **dos credenciales diferentes** en cada invocación, tanto preview como apply:

- `--github-token-stdin`: fine-grained PAT con `Contents: read` para el repositorio Composition y todos sus participantes privados.
- `--nuget-credentials-stdin GitHub`: usuario de GitHub y **PAT classic con `read:packages`**, únicamente para el feed NuGet cuyo nombre configurado sea `GitHub`. Cambiar `GitHub` por el nombre exacto del source en NuGet.Config.

Los argumentos indican **canales y nombres de fuente**, nunca el texto de los PAT. El ejecutable los solicita en modo oculto: primero PAT del repositorio, después usuario y PAT de paquetes. No se admite `--github-gcm` en Standalone. No conservar secretos en archivos, variables permanentes, historial, journal ni logs. Las credenciales NuGet se inyectan al proceso `dotnet restore` y no se usan en `build` o `publish`. Los administradores del host siguen pudiendo inspeccionar entornos de procesos: los PAT deben tener permisos mínimos y duración limitada.

## 3. Previsualizar antes de mutar

```powershell
.\app-publisher.exe install atom-dev-serviu/landing-composition v1.0.0.0-preview.1 Staging --root 'D:\Serviu\Publishing' --first-port 45100 --github-token-stdin --nuget-credentials-stdin GitHub
```

Verificar explícitamente el commit de la Composition, los participantes, los sitios/pools, los destinos y la clasificación de todos. La vista previa no escribe en IIS ni modifica los destinos de despliegue. La ejecución de scripts embebidos utiliza un espacio temporal privado que se elimina al terminar. Si hay `MissingIisSite`, `MissingDeploymentDirectory` o `FalseCoincidence`, **no proceder**. El preflight se repite antes de aprovisionar porque el estado de IIS puede cambiar entre inspección y ejecución.

## 4. Instalar exclusivamente sobre destinos nuevos

Cuando el operador tenga autorización y evidencias de que **todos** son candidatos limpios:

```powershell
.\app-publisher.exe install atom-dev-serviu/landing-composition v1.0.0.0-preview.1 Staging --root 'D:\Serviu\Publishing' --first-port 45100 --github-token-stdin --nuget-credentials-stdin GitHub --apply
```

El instalador abre un journal exclusivo bajo `ROOT\.publisher\attempts`, prepara artefactos a partir de los commits anclados, crea las carpetas y los objetos IIS detenidos y copia los resultados verificados.

Después enumera las rutas `appsettings.Staging.json` de cada aplicación. El **operador** debe configurarlas con los valores efectivos fuera de la terminal del publicador. No copiar secretos a chats, issues o logs. Solamente introducir `CONFIGURED` cuando los archivos estén revisados: cualquier otra respuesta deja el intento inconcluso y **exige intervención manual**. El programa comprueba la integridad no configurable de los artefactos antes del arranque.

Luego arranca pools y sitios, prueba HTTP(S) 200 en los health checks, verifica que la topología siga aislada y habilita en IIS `ServerAutoStart` y `AutoStart`. Finalmente escribe manifiestos de proveniencia, elimina los workspaces propios y marca el journal `Succeeded`. Una instalación no se reconoce por manifiesto sin journal terminado. El comando rechaza una segunda instalación de creación sobre sitios existentes.

Para HTTPS local puede suministrarse `--https-certificate-thumbprint=THUMBPRINT`, con un certificado de `LocalMachine\My` con clave privada y confianza para `localhost`. No existe un modo de despliegue externo por hostname en este corte.

## 5. Verificar después de instalar

Repetir el comando **sin** `--apply`. Un destino exitosamente instalado debe quedar clasificado `ExistingInstallationCandidate`, no como nuevo. Revisar manualmente la evidencia del intento en:

```text
ROOT\.publisher\attempts\attempt-<id>.json
ROOT\<repositorio>\publisher.manifest.json
```

Comprobar que el último evento del intento sea `Succeeded`, que cada manifiesto tenga el `attemptId` y las revisiones correctas, que los sitios y pools pertenezcan al repositorio esperado, y que los health checks respondan sin depender del publicador.

**Inicio tras reinicio:** `ServerAutoStart` y `AutoStart` hacen que IIS intente iniciar sitios y pools al arrancar Windows. No se activa `AlwaysRunning` ni `preloadEnabled`: la aplicación ASP.NET Core puede comenzar a atender con la primera solicitud. La prueba automática inspecciona los flags persistidos; **no equivale a un ensayo de reinicio de máquina**, que debe hacerse aparte en un laboratorio controlado.

## 6. Fallas y recuperación

Ante `InterventionRequired`, un journal sin `Succeeded`, un snapshot `.tmp` abandonado o cualquier coincidencia falsa:

1. **No reintentar `--apply`**. No borrar automáticamente sitios, pools, carpetas, manifiestos, workspaces ni journals.
2. Conservar una copia segura del journal y anotar la última fase persistida. Inspeccionar el estado real de IIS y disco con privilegios apropiados y sin exponer secretos.
3. Determinar si se falló antes de `ProvisioningStarted` (sin compromiso de mutación IIS previsto), durante provisión/copia/configuración/arranque, o después de escribir manifiestos.
4. Aislar o detener manualmente recursos solamente si el operador responsable confirma su pertenencia y la acción necesaria. Documentar qué se encontró y qué se modificó.
5. Abrir un incidente o una revisión de recuperación explícita. Este corte **no implementa rollback, resume, adopt ni upgrade**. No convertir un journal fallido en `Succeeded` artificialmente.

El journal está fuera de las carpetas servidas por IIS. Un directorio ocupado o con enlaces, un puerto en uso o un recurso IIS ajeno impide la instalación nueva.

## 7. Criterios para autorizar Serviu

Exigir workflow verde para el commit elegido, revisión del ejecutable `win-x64` contra el hash/commit del artefacto de CI, autorización sobre el host real, certificados y rutas comprobados, plan de respaldo/recuperación, configuración efectiva por responsables y una prueba de instalación en entorno no productivo antes de producción.

Referencias operativas oficiales:

- Microsoft IIS `Site.ServerAutoStart`: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.administration.site.serverautostart
- Microsoft IIS `ApplicationPool.AutoStart`: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.administration.applicationpool.autostart
- ASP.NET Core Hosting Bundle: https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/hosting-bundle
- IIS globalModules: https://learn.microsoft.com/en-us/iis/configuration/system.webserver/globalmodules/
