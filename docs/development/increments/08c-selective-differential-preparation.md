# Corte 02 — Incremento 08C: preparación diferencial selectiva

**Fecha:** 2026-12-03
**Repositorio:** `atom-dev-serviu/app-publisher`
**Rama:** `infer/cut-02-differential-publication`
**Modalidad:** staging de artefactos a workspace propio. No despliegue en IIS, no SQL, no actualización automática.

## 1. Necesidad y criterio

El primer laboratorio diferencial —Landing Composition → Account Management Composition— demuestra por planificación que cuatro Hosting ya instalados satisfacen el mismo commit propietario y que solo `account-management-hosting` exige nueva instalación. Sin embargo, el `PreparedComposition` del Corte 01 exige preparar todos los miembros de una Composition, de modo que **no se puede reutilizar para afirmar preparación diferencial**.

Una preparación diferencial válida exige **cobertura completa del objetivo**, pero **artefactos nuevos solo para operaciones seleccionadas**. Las aplicaciones `Conserve` no deben llamar a `PrepareApplication` ni recibir una nueva copia/reinicio solo para componer la topología requerida.

## 2. Semántica en Spaces

- `DifferentialPreparationScope` toma el `DifferentialPublicationCandidate`, rechaza el plan entero si hay cualquier `Block`, conserva el orden de arranque y separa `Selected` (`Install`/`Update` admisibles) de `Conserved`. Un plan sin modificaciones no necesita y no inicia preparación.
- `PreparedDifferentialComposition` **no es** `PreparedComposition`. Su existencia exige un workspace cuya Composition completa sea idéntica a la verificada y un conjunto exacto (ni faltantes ni extras ni duplicados) de artefactos seleccionados en el mismo ambiente y workspace.
- `StagedDifferentialPreparation` requiere que la decisión reobservada sea idéntica a la inicial, que los artefactos se vuelvan a verificar por manifest SHA-256/tamaños y que el espacio libre observado cubra al menos la suma de artefactos seleccionados por volumen. No certifica capacidad futura ni concede ejecución.

## 3. Operaciones Work y realización Grounding

- `PrepareDifferentialComposition` recibe el plan ya verificado. Antes de cualquier `Restore`/`Build`/`Publish`, adquiere de nuevo el código fuente, reconstruye `PreparationWorkspace` y compara **todo** `VersionedComposition` con el plan. Si hubo cambio de tag/commit/gitlinks/topología, falla sin preparar Hosting alguno.
- Usa la Feature existente `PrepareApplication` **solo** para la secuencia `Selected`; la primera falla cancela el resto.
- `StageDifferentialPreparation` orquesta `PlanDifferentialPublication`, preparación selectiva, nueva inspección de fuente y bindings, lectura fresca de journal, estado IIS, integridad de archivos y salud, y reobservación de artefactos.
- `DifferentialStagingAlgebra` expone solo las capacidades requeridas; no incluye capacidades de copia a IIS, startup, SQL ni avance de journal.
- `DotnetArtifactBuilder.ObserveArtifacts(PreparedDifferentialComposition)` calcula hashes solo de los nuevos artefactos, dentro de la carpeta cuyo checkout pertenece al runtime. El builder existente verifica confinamiento y no revela logs arbitrarios de compilación.
- `CommandLine` agrega `prepare-diff`. Ante éxito conserva el workspace de diagnóstico para revisión; ante fallo intenta eliminar exclusivamente los workspaces creados por esa invocación (si la limpieza falla, no autoriza intervención en IIS).

## 4. Comando

```powershell
app-publisher prepare-diff account-management v0.1 Staging
```

**Nombre, tag y ambiente son ilustrativos**: requieren perfil configurado, tag elegible, journal protegido, IIS Windows x64 observable, aplicaciones existentes sanas y configuración del operador. Con `--github-token-stdin` puede obtener un token de Git únicamente por entrada segura.

No acepta `--apply`, `--absolve-iis-status` ni permisos implícitos de publicación. No altera IIS, los archivos ya instalados, configuración efectiva ni BD. Si alguna aplicación está en `Block`, **no hay checkout de preparación ni compilación**.

Nota importante: `dotnet restore/build/publish` para un Hosting seleccionado **puede compilar dependencias transitivas de ese proyecto** si MSBuild las referencia. La garantía implementada se refiere a no invocar la Feature de preparación para los cuatro Hosting `Conserve` y a no producir artefactos de publicación independientes para ellos, no a impedir toda compilación transitiva de bibliotecas compartidas.

## 5. Pruebas y alcance

| Caso | Evidencia esperada |
| --- | --- |
| 4 Conserve + 1 Install | Solo `account-management-hosting` recibe Restore → Build → Publish |
| Un `Block` global | Ni adquisición de workspace ni compilación |
| Ningún cambio | No se adquiere código ni se generan artefactos |
| Gitlinks/commits desplazados durante adquisición | Se aborta antes del primer Restore |
| Compilación seleccionada falla | No se continúa a Publish ni a recursos posteriores |
| Historia, integridad/salud o capacidad cambian tras construir | El staging es rechazado |
| Manifest faltante, extra, duplicado o alterado | Se rechaza `PreparedDifferentialComposition` o el staging |
| Repositorios Git locales con cinco Hosting de fixture | Una compilación/publish **.NET real** produce solo el artefacto del nuevo Product; los cuatro Hosting previos son simulados mediante journal/IIS/archivos, no desplegados |

Los tests usan operaciones reales del SDK solo sobre **repositorios y workspaces locales de fixture**, sin credenciales ni fuentes privadas de SERVIU. La verificación en GitHub Actions debe consultarse contra el **último commit** del PR #2; no se infiere aprobación por solo escribir tests.

## 6. Límites abiertos

1. No hay mecanismo de admisión/exclusión atómica ni journal diferencial de ejecución. Un plan o staging aceptado **no autoriza** materialización.
2. No se implementó aún actualización real, rollback, recuperación ni migraciones SQL. El caso de Account Service con SHA más nuevo permanece bloqueado sin revisión de compatibilidad.
3. La configuración `Landing__AccountManagementUrl`, la navegación completa y eventuales reinicios de Landing son responsabilidades explícitas a resolver con el operador; un health HTTP 200 no certifica integración.
4. La observación y los tags pueden cambiar inmediatamente después del staging. La **siguiente Feature de ejecución** debe volver a comprobar todo bajo control de concurrencia apropiado.
5. No se ha ejecutado la transición real Landing → Account Management en IIS. El laboratorio completo de instalación diferencial sigue pendiente.

## 7. Próximo incremento

Realizar la admisión y ejecución diferencial segura **con journal nuevo**, reevaluación previa a cualquier efecto irreversible y protección explícita de las cuatro instalaciones conservadas; primero en IIS efímero local. No asumir que el journal de Corte 01 puede representar el flujo parcial sin una revisión semántica de sus transiciones.
