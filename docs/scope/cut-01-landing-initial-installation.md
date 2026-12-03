# Corte 01 — Primera instalación de Landing Composition

Fecha: 2026-11-26.
Estado: alcance histórico acordado. Para el estado de implementación y evidencia, consultar el [checkpoint de incrementos](../development/increments/README.md).
Antecedentes: [Levantamiento de Alcance](../behavior-matrix-review.md), [Decisión 001 — VSlices/C#](../decisions/001-powershell-to-vslices-csharp.md).

## Propósito y secuencia

Realizar la primera instalación coordinada de Landing Composition mediante una CLI VSlices/C#, verificándola en el IIS local del computador de Hernán. Los casos posteriores serán Account Management Composition y Endorsment Composition. El corte no acredita despliegue ni promoción en SERVIU.

## Frontera inicial (LC01, LC02, LC03, LC05)

Windows, IIS, SDK .NET y SQL Server disponibles. Los sitios y rutas físicas correspondientes de IIS están preparados previamente por el responsable del ambiente. Existe una base Serviu vacía, sin esquemas de aplicaciones. No existen aplicaciones desplegadas ni historial de publicaciones. Publisher instala aplicaciones sobre los recursos preparados; no provisiona Windows, IIS, SQL Server, sitios ni bases de datos. Verifica prerrequisitos y rechaza destinos con instalaciones existentes no reconocidas. El ambiente efectivo del corte es un laboratorio local, no Staging ni Production de SERVIU; las configuraciones estándar de ASP.NET Core siguen siendo Staging/Production, sin crear un tercer ambiente de aplicación llamado Laboratory. Se propone usar Staging para el ensayo local; valor a ratificar.

## Participantes y descubrimiento

Según el AppHost actual de landing-composition en main, los participantes conocidos son Identities.Hosting (identity-service, /readyz), Accounts.Hosting (account-service, /readyz), Folders.Hosting (folder-service-v2, /healthz) y Landing.Hosting (landing-product, /healthz). El inventario efectivo se obtiene del AppHost del tag objetivo y sus referencias, no de esta lista. La estructura actual establece Identity antes de Account y Landing después de los tres servicios; SQL Server compartido es infraestructura externa. No ejecutar el AppHost de desarrollo/E2E como despliegue real ni heredar sus secretos, certificados o base desechable. Validar las dependencias del tag efectivo.

## Credenciales y configuración (LC04)

Responsabilidades expresadas por Hernán: SERVIU proporciona credenciales SSO y BD; Atom-Dev proporciona credenciales GitHub mediante Fine-grained PAT como parámetro. En laboratorio el responsable local proporciona equivalentes de prueba. No almacenar secretos en perfiles, logs, repositorio ni argumentos de proceso visibles; se propone entrada segura interactiva o parámetro que reciba una referencia a un secreto, no el token literal en la línea de comandos. El mecanismo de entrada queda pendiente de ratificación. El operador suministra un token de alcance mínimo y vigencia limitada; el publicador no emite automáticamente el PAT. Limpiar referencias al concluir; la revocación/expiración y responsabilidad del emisor deben aclararse, sin prometer revocación automática de PAT. Esta elección modifica para el corte el objetivo general T01 de emisión automática; no lo elimina del alcance general. Acceso NuGet independiente si requerido. Custodia concreta de secretos SSO/BD y configuración de endpoints, certificados y credenciales técnicas sigue por definir antes de la ejecución integrada.

## Comportamiento incluido

- Perfil landing y selección explícita de tag y ambiente; PlanOnly sin modificar instalaciones.
- Validación de última versión de Composition conforme a la política acordada, commits fijados y correspondencia con tags propios de servicios/productos. Rechazar ambigüedad o AppHost ausente.
- Workspace autocontenido creado desde cero; autenticación temporal para recuperar fuentes y dependencias.
- Descubrir aplicaciones, validar destinos IIS preparados, requisitos, recursos y configuración; presentar plan completo.
- Restore, Build y Publish Release de todas las aplicaciones requeridas antes de intervenir destinos.
- Primera instalación coordinada y arranque según dependencias, con migraciones propias durante el arranque cuando corresponda.
- Comprobar health checks de todos los Hosting, registrar resultado, versiones/SHAs, destinos e integridad; limpiar workspace tras éxito.
- Diagnóstico por etapa, cancelación segura, registro persistente de operación incompleta y tratamiento de primera instalación fallida.

## Fallos y recuperación (LC06)

Si falla la preparación, no desplegar ninguna aplicación. Si falla la instalación y existe evidencia suficiente de que no ocurrieron efectos irreversibles, recuperar únicamente recursos creados por la ejecución cuando sea seguro. Si se aplicaron migraciones SQL o no puede descartarse que se aplicaran, detener el avance, registrar estado incompleto, conservar evidencia y requerir intervención explícita antes de recuperar recursos. No revertir automáticamente migraciones, borrar la base, ni declarar recuperado el estado inicial. La cancelación posterior a efectos irreversibles respeta el mismo límite.

## Criterio de cierre (LC07)

En laboratorio, desde las condiciones iniciales descritas, el Publisher obtiene una versión válida, descubre y prepara todos sus participantes, los instala en IIS, verifica satisfactoriamente los health checks de todos los Hosting del objetivo y conserva evidencia del estado instalado para el corte siguiente. Los escenarios de fallo incluidos deben demostrar que no se declara éxito falso. No se exige una matriz funcional E2E de Landing como criterio de cierre de este corte. Los health checks no acreditan registro, login, SSO, autorización, funcionamiento transversal completo ni promoción productiva.

## Fuera del corte

Actualizaciones de instalaciones existentes, publicación diferencial, reparación, downgrade, incorporación de instalaciones manuales, retiro de aplicaciones, conflictos y coordinación multi-Composition, concurrencia grupal y transiciones sin exposición de versiones mixtas; provisionamiento de infraestructura; despliegue efectivo SERVIU. Los asuntos y requisitos del levantamiento general se conservan.

## Pregunta adicional sobre perfiles CLI

Es viable ofrecer comandos para crear, consultar y validar perfiles del Publisher sin editar archivos manualmente. Se propone considerarlos una capacidad auxiliar, no un requisito de cierre del corte hasta acordar su alcance. Los perfiles del Publisher no son Application Pools de IIS ni perfiles .pubxml de MSBuild. No se crearán automáticamente recursos IIS como consecuencia de crear un perfil.

## Pendientes de realización

Definir formato y ubicación del perfil, entrada segura del PAT, gestión de expiración/revocación, configuración concreta del laboratorio (rutas, sitios, pools, endpoints, SQL, certificados y secretos), declaración de tags de participantes y criterios de selección de última versión. La existencia/validez de tags y la autorización real de publicación Landing no están certificadas. No introducir valores ficticios como configuración efectiva. Este documento consolida alcance; no define todavía clases, Features, Spaces, persistencia ni implementación.

## Explicit operational amendment — 2026-12-03

The environment owner, not Publisher, establishes SQL Server availability and initial database readiness. Publisher must not connect to SQL, request connection strings or block publication on a SQL inspection. This changes who verifies the initial boundary, not the real need for the appropriate database when applications start. No SQL migration rollback is introduced. Staging/Production appsettings are supplied and validated by the owner; Publisher generates null-only templates as agreed separately.

IIS status is strict by default; the operator may explicitly absolve it via `--absolve-iis-status`, with a warning, to materialize files into authorized physical destinations and configure IIS manually afterward. This does not waive destination integrity, source/version, SDK/runtime or permissions. It is a file-only outcome, not proof of the original LC07 health criterion.
