# Corte 02 — Incremento 08E: reconciliar la publicación diferencial con Standalone

**Referencia:** `main` en commit `4beb26585fd5ee1395adf24727008c40397e767e` — merge de PR #9.
**Rama de trabajo:** `infer/cut-02-differential-publication`, PR #2 draft.
**Fecha:** 6 de diciembre de 2026.
**Límite:** implementación y pruebas sintéticas; ninguna instalación real de SERVIU autorizada.

## 1. Cambio de contrato

El flujo anterior esperaba perfiles y `DeploymentBindingSet` declarados antes de instalar, más historial `FilePublicationJournal` en el directorio del usuario. En `main`, el procedimiento operativo **es Standalone**:

```powershell
app-publisher install OWNER/REPO TAG ENV --root PATH --first-port PORT [--github-gcm] [--apply]
```

Su autoridad de software es la Composition verificada y los gitlinks/participant tags; la identidad IIS se deriva del repositorio propietario. Su evidencia es `publisher.manifest.json` (schema 1) y el journal exclusivo `ROOT\.publisher\attempts\attempt-<id>.json`, cuyo último evento debe ser `Succeeded`. El journal anterior no es fuente de procedencia del nuevo instalador.

## 2. Dos incompatibilidades verificadas

1. **Ordenamiento y puertos:** `StandaloneInstallationPlan` asignaba consecutivamente los puertos en orden alfabético de recursos. Una Composition con un participante adicional al principio cambiaría los puertos de todos los siguientes. Los sitios conservados no deben ser modificados para resolverlo.
2. **Procedencia entre Compositions:** `StandaloneCoincidence` antiguo exige que el manifest instalado tenga exactamente la Composition y el tag solicitados. Un participante verdaderamente compartido proviene de una instalación anterior con otra Composition; no es una coincidencia falsa por sí mismo. La lectura `ObserveStandaloneIis.ps1` ya comprueba el manifiesto contra **su journal de origen** terminado en éxito, independientemente de cuál Composition estemos solicitando ahora.

## 3. Realización

- `StandaloneIisInspector` ahora observa también el puerto real y el protocolo de un único binding loopback. No puede aceptar un sitio con múltiples bindings o protocolo inesperado.
- `StandaloneInstallationPlan` acepta un conjunto explícito y sin duplicados de puertos conservados; construye nuevos destinos sobre los puertos restantes, sin renumerar instalaciones previas. Se mantiene exactamente igual el comportamiento cuando no existen participantes anteriores.
- `StandaloneDifferentialCandidate.ReconcilePorts` toma solamente puertos de instalaciones con identidad y procedencia exactas verificadas; no adopta puertos de sitios ajenos. `Transform` vuelve a clasificar sobre una **segunda observación** con las direcciones reconciliadas: `Conserve`, `Install` o `Block`.
- `InspectStandaloneDifferentialInstallation` y `ExecuteStandaloneDifferentialInstallation` preservan el límite Work/Spaces. El CLI `install` usa el mismo comando de antes para vista previa y ejecución.
- La ejecución de `StandaloneIisInstaller.InstallDifferential` reutiliza el mismo lock de root/journal, adquiere fuente y verifica commits, compila/publica **solo seleccionados**, aprovisiona exclusivamente sus sitios/pools/destinos, pide únicamente su configuración, arranca/verifica salud y habilita su AutoStart. Conserva físicamente los recursos anteriores y nunca reescribe sus manifests o journals. El nuevo journal registra eventos `ConservedVerified` de los compartidos, además de `CopyStarted` únicamente para nuevos.
- `ObserveConservedFiles` calcula hashes de los archivos ajenos a configuración en cada instalación previa, preservando la privacidad de `appsettings*.json`. Compara los archivos antes/después y exige archivo de entorno, `publisher.manifest.json` y health HTTP 200. Esto demuestra no interferencia durante el intento, **no** la identidad histórica íntegra de los bytes originalmente instalados.
- Los éxitos diferenciales de Standalone quedan representados por el journal compartido `schemaVersion=1` y los manifests de cada aplicación nueva con la Composition/Tag actuales. Los manifests viejos conservan su Composition/Tag originales y sus intentos originales, que el inspector vuelve a verificar al reutilizarlos.

## 4. Pruebas y alcance de la evidencia

- Pruebas puras `StandaloneDifferentialTests`: escenario realista **4 Conserve + 1 Install** con puertos originales intactos, rechazo de drift, manifest faltante, bindings falsos, pool no exclusivo y asignación duplicada.
- IIS desechable Windows `StandaloneDifferentialWindowsIisTests`: se instala una Composition sintética, se instala otra con **1 Conserve + 1 Install**, se comparan SHA256 del antiguo DLL y manifest, se revisan puertos, se verifica que el journal no tenga `CopyStarted` sobre el conservado y que termine en `Succeeded`. El CI utiliza el Hosting Bundle fijado, sin credenciales privadas ni SERVIU.
- La suite anterior de Corte 02 (modelado y protocolo legacy) sigue separada y se ejecuta con el job de regresiones, junto al E2E Standalone.

## 5. Decisiones explícitas y límites

- `Conserve` solo si repositorio, etiqueta y commit propietario son iguales a los requeridos y el journal original `Succeeded` respalda el manifesto. La Composition de origen puede diferir; no se adopta cualquier carpeta por su nombre.
- Un cambio de commit o etiqueta queda **bloqueado**. No se realiza actualización de Account Service ni migración SQL.
- El puerto de una aplicación conservada tiene autoridad en la instalación previa observada; `--first-port` sigue siendo la semilla para buscar puertos nuevos. Si alguno de los candidatos nuevos está ocupado por otra aplicación, se bloquea; nunca se reasigna un puerto de una instalación existente.
- Cada fracaso después de apertura del journal exige intervención y no desencadena rollback, auto-recuperación ni limpieza de recursos ajenos. Un `InterventionRequired` existente bloquea la apertura de un nuevo intento.
- Este flujo solo cubre sitios root aislados en loopback HTTP o HTTPS local admitido por Standalone. No certifica DNS/SNI, subaplicaciones, cambios SQL ni integración funcional entre las dos aplicaciones cliente.
- La prueba sintética no autoriza su uso sobre el host real de SERVIU. El intento local anterior descrito en `standalone-installation-checkpoint.md` requiere un procedimiento humano separado de reconciliación.

## 6. Verificación

Se debe consultar el workflow de la revisión exacta antes de declarar éxito: [Actions](https://github.com/atom-dev-serviu/app-publisher/actions?query=branch%3Ainfer%2Fcut-02-differential-publication). La ruta crítica es la prueba IIS real sobre Windows desechable, seguida por build Release y regresiones del Corte 02. No confundir pruebas de Work simuladas con despliegue real.
