# Incremento 09 — Inicialización de un servicio independiente

**Estado:** PR experimental; laboratorio Windows/IIS y publicación del tag propietario pendientes.

## Caso conductor

`atom-dev-serviu/api-gateway-segurity` es un servicio ASP.NET Core 10/YARP sin AppHost Aspire, gitlinks ni `publication-tags.json`. El comando `install` exige una Composition y **no** debe fingirse que este repositorio es una Composition.

El incremento introduce un segundo camino de inicialización:

```powershell
.\app-publisher.exe init atom-dev-serviu/api-gateway-segurity v1.0.0.0-preview.1 --root 'C:\inetpub\Serviu' --first-port 45100 --github-gcm
```

Previsualiza la procedencia, el destino y el primer puerto disponible **desde la semilla**. Los cinco sitios ya instalados ocupan 45100–45104, de modo que **si no hay otros puertos ocupados** el candidato sería 45105. El puerto es una observación, no una reserva permanente, y se revalida antes de intervenir.

El comando exige la raíz explícita; el ejemplo abreviado `init OWNER/REPO TAG` no puede inferir de modo seguro dónde instalar. No se establecen valores de red distintos de HTTP loopback.

## Realización

- Resolución de un tag remoto no obsoleto mediante el lector existente y verificación del objeto + commit durante checkout.
- Descubrimiento restringido de **un** proyecto ASP.NET Core Web SDK (sin ejecutar AppHost ni requerir Composition).
- Preparación de `dotnet restore/publish` en un workspace temporal propietario.
- Comprobación IIS previa a efectos; nombre del site/pool derivado del repositorio; rechazo de colisiones de ruta/puerto.
- `--apply` crea un sitio y pool aislados con un solo binding `127.0.0.1:PUERTO`, copia desde artefactos observados y pide intervención explícita para configuración.
- Para el gateway se configura automáticamente `GATEWAY_ACCESS_MODE=passthrough` en `web.config` y **no** se requiere secreto ni upstream. Este modo exige una versión del gateway que lo soporte (PR independiente). El modo protegido de Railway permanece separado.
- En el gateway se verifica la plantilla de `web.config` sin cambios del operador; luego se inicia IIS, se consulta `/healthz`, se habilita autostart y se registra `Succeeded`. Para otros servicios, el handoff de configuración puede ser obligatorio.
- El intento se escribe en `ROOT\.publisher\attempts`, bajo el mismo lock y envelope schema-1 que las Compositions. La identidad del servicio queda en un manifest independiente `publisher.service-manifest.json`, sin suponer adopción automática futura como participante de otra Composition.

## Límites operativos

- No habilita DNS, certificados, HTTPS, SNI, bindings múltiples, rutas dinámicas ni actualizaciones.
- No configura `GATEWAY_HOST_ROUTES`: el gateway inicia en modo `passthrough` con `/healthz`, pero sin rutas todavía no puede redirigir solicitudes a Products y responde 404 a destinos desconocidos. El routing se agregará en el siguiente incremento.
- No gestiona migraciones, SQL, usuarios, secretos, cookies ni certificados de otros servicios.
- No modifica sitios/pools existentes; un sitio con el nombre destino bloquea `init`.
- Requiere IIS y herramientas .NET 10 en Windows x64 y consola elevada.
- El checkout y la compilación de una fuente remota implican ejecutar tareas MSBuild del propietario: solamente usar tags de repositorios **autorizados y revisados**.
- Un fallo tras abrir el journal queda como `InterventionRequired`; **no reintentar `--apply`** ni borrar objetos IIS automáticamente. Se requiere reconciliación manual.
- El origen del gateway necesita un **tag Git real**; la versión indicada en esta página era un objetivo solicitado, no evidencia de publicación existente.
- El gateway IIS no incluye secreto diario. El modo `passthrough` tampoco reemplaza autenticación/autorización de los Products; no exponerlos públicamente sin la revisión de seguridad correspondiente.

## Aplicación tras la inspección

```powershell
.\app-publisher.exe init atom-dev-serviu/api-gateway-segurity v1.0.0.0-preview.1 --root 'C:\inetpub\Serviu' --first-port 45100 --github-gcm --apply
```

Para el gateway se configura el modo `passthrough` durante la publicación, sin intervención manual sobre secretos ni upstream. La revisión de rutas y DNS es posterior.

**No ejecutar en un entorno real solo porque el PR compile.** Requiere una prueba Windows/IIS desechable que demuestre intervención selectiva, control de errores y ausencia de efectos sobre Landing/Account Management.
