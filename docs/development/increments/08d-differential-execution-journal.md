# Corte 02 — Incremento 08D: admisión y journal de ejecución diferencial

**Fecha:** 2026-12-03
**Rama:** `infer/cut-02-differential-publication`
**Modalidad:** construcción del mecanismo y pruebas sintéticas. **Sin copiar, iniciar, reiniciar, configurar o publicar en IIS real**.

## 1. Problema

El journal del Corte 01 representa exclusivamente instalación de toda la Composition. Reutilizar su `PublicationAttempt` para una Composition de cinco aplicaciones, cuando solo se debe copiar el quinto Hosting, inventaría cuatro copias inexistentes y perdería la identidad de los recursos conservados. Además, mientras exista una ejecución parcial en progreso, otro proceso Publisher no puede abrir un nuevo intento sobre los mismos recursos o tratar la instalación como inexistente.

## 2. Semántica implementada

- `DifferentialAttemptManifest` retiene la Composition/versionado verificado, bindings, workspace, las identidades instaladas de los cinco recursos y el estado de cada uno. Para este primer protocolo se admiten exclusivamente `Install` y `Conserve`; `Update` queda expresamente fuera.
- Toda aplicación `Install` exige artefacto preparado con manifiesto y archivo de entorno; ninguna `Conserve` lleva artefacto nuevo. Se exige cobertura exacta de la topología, identidades coincidentes, commit propietario exacto y al menos una instalación nueva.
- `DifferentialPublicationAttempt` mantiene una máquina evolvable específica: registro previo de intención de copia, copia verificada por recurso, handoff de configuración, confirmación, intención de arranque, salud verificada, conservación reverificada, limpieza de workspace y éxito. `Succeeded` prematuro, recursos fuera de secuencia, reescritura histórica y entradas posteriores a un terminal se rechazan.
- Ante error antes del handoff puede registrarse `FailedBeforeStartup`/cancelación y recovery acotada; después del handoff, `InterventionRequired` sin rollback automático. Fallos o ambigüedad en el avance del journal detienen los efectos.
- `DifferentialAttemptAdmission` comprueba el historial inicial y diferencial, instalación registrada exacta para cada `Conserve`, ausencia de destino ocupado previamente para `Install`, no reutilización de workspaces, ausencia de intentos pendientes, y consistencia de tags/commits históricos. Entradas manuales `FilesPublished` no acreditan instalación de IIS.

## 3. Persistencia y exclusión

- `FileDifferentialPublicationJournal` implementa almacenamiento separado `diff-attempt-<guid>.json` **formato 2**, bajo el mismo directorio privado del journal existente. No modifica el formato 1 de los intentos iniciales.
- El acto de apertura usa el mismo `.open.lock` que el Corte 01, relee ambas historias dentro de la sección crítica y rechaza solapamientos e intentos aún sin resolver. Los avances se realizan mediante comparación de snapshots anteriores y un archivo de lock por intento; cada escritura se hace vía temporal, flush y renombrado. No es una transacción IIS/filesystem/journal ni un log inmune a manipulación.
- El journal inicial rechaza una apertura cuando existe un intento diferencial sin recovery verificada. La lectura inicial ordinaria falla cerrada en esos casos, **incluidos éxitos diferenciales aún no incorporados como procedencia al planificador**. El historial diferencial no se infiere como historia de Corte 01.
- La consulta no mutadora está disponible mediante `publication diff list` y `publication diff status ATTEMPT_ID`. Ningún comando de estas rutas tiene `--apply`.

## 4. Work y pruebas

`OpenDifferentialAttempt` y `RecordDifferentialEvent` mantienen sus propios Algebras de capacidades mínimas. `ExecuteDifferentialInstallation` compone revalidación, admisión, copy/start/health **solo de los seleccionados**, confirmación del operador, reverificación de conservados, cleanup y tratamiento distinto de fallos pre-handoff, post-handoff y journal incierto.

`DifferentialExecutionAlgebra` conecta capacidades a esa Feature. Las pruebas utilizan el journal **real** en un directorio temporal junto con un intento inicial exitoso reconstruido vía sus transiciones CAS, y una realización sintética de los efectos externos. Comprueban el orden de las transiciones, no intervención de los cuatro Hosting conservados y rechazo de reintentos antes de recovery.

El estado definitivo de Windows y Ubuntu se obtiene en el [CI del PR #2](https://github.com/atom-dev-serviu/app-publisher/pull/2/checks). La existencia de pruebas sintéticas no certifica instalaciones IIS completas.

## 5. Responsabilidades y pendientes

- **Todavía no existe un adapter de Grounding para ejecutar este Work sobre IIS**, ni `publish-diff`. No es correcto afirmar que Account Management Product fue instalado.
- Faltan validación justo antes de cada efecto sobre IIS (sin asumir ausencia de concurrencia externa), infraestructura real seleccionada de loopback, certificados/puertos, confirmación de configuración y navegación Landing → Account Management.
- No existe todavía proyección de un **éxito diferencial** como nueva procedencia instalada de lectura para `plan-diff`; actualmente se bloquean nuevas operaciones mientras no haya reconciliación explícita. Es deliberadamente más restrictivo que asumir la publicación completa de una Composition inexistente.
- El journal no es un sistema transaccional ni tiene locks alrededor de todo el proceso externo; los CAS/locks de apertura impiden colisiones entre invocaciones cooperativas de Publisher, no cambios manuales de IIS/SQL. Persistencia por snapshot no equivale a consenso distribuido.
- No se habilitan `Update` de Account Service, migraciones SQL ni rollback post-handoff.

**Siguiente realización:** adaptar el executor a IIS **efímero y aislado** con una sola instalación nueva; revalidar conservación antes y después sin exponer configuración efectiva; certificar que los cuatro recursos conservados no fueron copiados ni reiniciados; incorporar éxito diferencial como procedencia de instalación sin romper Corte 01. No habilitar publicación real antes de cerrar esas evidencias.

## Reconciliación con el instalador vigente de main

A partir del merge de PR #9, el camino operativo corresponde a `install OWNER/REPO TAG ENV --root ... --first-port ...`, con journal en `ROOT\\.publisher\\attempts`. Las entidades del 08D y sus efectos simulados quedan como trayectoria experimental del modelo anterior basado en perfiles. **No se trasladan automáticamente sus intentos ni sus garantías al nuevo journal.**

El Incremento 08E establece la adaptación autónoma a Standalone: inspección/reconciliación de puertos, `Conserve` justificado por manifiesto + journal original `Succeeded`, efectos IIS limitados a `Install`, conservación de procesos y destinos preexistentes, y pruebas de laboratorio. Véase [08E](08e-standalone-differential-reconciliation.md).
