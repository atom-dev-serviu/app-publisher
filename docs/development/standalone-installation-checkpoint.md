# App Publisher Standalone — checkpoint de implementación

**Fecha:** 2026-12-04  
**Rama:** `feat/standalone-composition-installation`  
**PR:** https://github.com/atom-dev-serviu/app-publisher/pull/9 (draft)

## Estado alcanzado

El flujo `install` es independiente de Profiles y de las vinculaciones persistidas del publicador anterior. Resuelve una **Composition identificada por repositorio y tag**, incluyendo los commits anclados de los participantes, observa IIS y deriva una instalación por nombre corto de repositorio propietario.

Hay dos modos:

- Sin `--apply`: **preview sin mutaciones**, con clasificación por target.
- Con `--apply`: creación inicial autorizada exclusivamente si todos los destinos son nuevos. Prepara artefactos, crea IIS en estado detenido, solicita configuración, verifica salud, habilita inicio automático, emite manifiestos vinculados a un journal y comprueba la instalación final.

El E2E de GitHub Actions sobre Windows desechable validó la instalación sintética completa el **4 de diciembre de 2026** (run 47326020485, 17/17 tests, ejecutable de archivo único). Posteriormente, el primer intento local sobre una Composition real preparó los cuatro artefactos y creó los cuatro sitios IIS, pero quedó en `InterventionRequired` inmediatamente después de `ProvisioningStarted`, sin llegar a copiar archivos.

La investigación local reprodujo un fallo de carga de `Microsoft.PowerShell.Security` bajo Windows PowerShell 5.1 (`FormatXmlUpdateException`, miembros de tipo duplicados), que impedía ejecutar `Get-Acl`. Se implementa una corrección para utilizar APIs ACL de .NET Framework de forma directa, persistir y comprobar explícitamente la regla de lectura del pool. **No atribuir éxito a esta corrección nueva hasta otra ejecución CI y un ensayo local en destino limpio.**

**Advertencia:** el intento local `ea3b037e521248d48118af5a34b35eae` y sus cuatro sitios/carpetas existentes no deben limpiarse ni reintentarse automáticamente. Requieren una decisión de recuperación explícita y documentada.

## Autoridades y límites

- **Código:** Composition versionada, AppHost y gitlinks; los sitios, pools y rutas se derivan de los propietarios verificables.
- **Operación:** entorno, raíz, puerto inicial, acceso GitHub y certificado HTTPS opcional aportados por el operador.
- **Evidencia:** IIS, filesystem, manifiestos `publisher.manifest.json` y `ROOT\.publisher\attempts`.
- **Prohibido:** adoptar un destino solamente por su nombre, actualizar instalaciones existentes, reemplazar sitios/pools de terceros, ejecutar rollback automático o inferir que un manifiesto sin journal exitoso representa una instalación íntegra.
- **Red:** bindings iniciales en loopback `127.0.0.1`; no exposición de dominio externo, firewall o reverse proxy.
- **Persistencia tras reinicio:** tras comprobar salud, se habilitan `Site.ServerAutoStart` y `ApplicationPool.AutoStart`. Esto configura el inicio automático de **IIS**; no equivale a probar un reinicio físico de Windows ni a activar `AlwaysRunning` / `preloadEnabled`.

## Estados de coincidencia

| IIS | Carpeta | Resultado |
| --- | --- | --- |
| No existe | No existe | `CreationCandidate` (solo candidato, sujeto a preflight) |
| Existe | Existe y coincide con evidencia verificable | `ExistingInstallationCandidate` (sin actualización) |
| No existe | Existe | `MissingIisSite` (rechazar) |
| Existe | No existe | `MissingDeploymentDirectory` (rechazar) |
| Inconsistente o vinculado | Cualquier | `FalseCoincidence` (rechazar) |

Para reconocer una instalación previa se exigen identidad del participante, versión y commit exactos, Composition y tag, topología y configuración IIS esperada, y `attemptId` con journal terminal `Succeeded`. **No es un hash criptográfico de todo el contenido instalado**, ni una garantía de salud permanente.

## Evidencia, pruebas y aspectos pendientes

- Suite separada: `tests/Publisher.StandaloneTests`. La CI del flujo anterior no bloquea Standalone.
- E2E IIS sintético: crea un proyecto web y una Composition con gitlink, prueba directorio ocupado, `--apply` a través de Work/Grounding, manifiesto, journal y rechazo de repetición.
- Pendiente: validar el nuevo flujo de arranque automático y los controles de interrupción con CI, probar HTTPS con certificado local confiable, reinicio efectivo de Windows/IIS en laboratorio y revisión operacional previa a usarlo en Serviu.
- **No se ha publicado en los servidores de Serviu, ni se ha fusionado a main.**

Guía operativa: [standalone-installation-runbook.md](standalone-installation-runbook.md).
