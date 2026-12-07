# Corte 02 — Caso conductor: Landing → Account Management

**Fecha:** 2026-12-03  
**Estado:** Realización incremental iniciada. Este documento **no certifica** instalaciones reales ni sustituye las pruebas.  
**Alcance autorizado:** rama de App Publisher, laboratorio sintético y PR; sin merge, tags propietarios ni intervenciones IIS/SQL reales.

## 1. Corrección del caso conductor

La orientación inicial del bootstrap proponía instalar primero Landing Composition y luego Endorsment Composition. Al contrastar los gitlinks de sus `main`, los cuatro participantes compartidos tenían commits diferentes. Esto mezclaba dos problemas: reconocer instalaciones compartidas y decidir actualizaciones compatibles.

Se adopta **Landing Composition → Account Management Composition** como primer laboratorio diferencial. En los árboles reales de `main` consultados el 2026-12-03:

| Propietario | Landing | Account Management | Resultado esperado |
| --- | --- | --- | --- |
| `services/identity-service` | `9bcf4920569808c755bc2ddf142e82914676bea1` | mismo SHA | Conservar, si instalación verificada |
| `services/account-service` | `8d3842f287e0c5cbf64f873097f38ca1f7625636` | mismo SHA | Conservar, si instalación verificada |
| `services/folder-service-v2` | `7b3c2585acb01eabb178e8097a1fa01bb0926a39` | mismo SHA | Conservar, si instalación verificada |
| `products/landing-product` | `f02e21db7c1e5d8330f9af09d0e4cf9c2d06295a` | mismo SHA | Conservar, si instalación verificada |
| `products/account-management-product` | ausente | `7e20c059d5281ff2b9aef827ca0e934e6b86e0e6` | Instalar, si destino autorizado y vacío |

Fuente propietaria: árboles Git efectivos, no tablas históricas de README.
- [Landing Composition main](https://github.com/atom-dev-serviu/landing-composition/tree/main)
- [Account Management Composition main](https://github.com/atom-dev-serviu/account-management-composition/tree/main)

El AppHost de Account Management introduce `account-management-hosting`, que espera a `landing-hosting`. Los otros cuatro recursos están presentes en ambas Compositions.

## 2. Escenario mínimo de aceptación

1. Instalar sintéticamente cuatro aplicaciones de Landing y persistir una publicación exitosa en el journal de Corte 01.
2. Resolver el estado objetivo de Account Management, con sus cinco participantes fijados.
3. Identificar las cuatro instalaciones anteriores **por propietario, proyecto y destino autorizado**, no por Composition, perfil, alias o tag.
4. Releer el journal y observar estado de IIS, archivos administrados, configuración presente y salud. El journal no sustituye ninguna observación actual.
5. Obtener un plan explícito `4 × Conserve` + `1 × Install`. No recompilar, copiar ni reiniciar los cuatro binarios satisfechos.
6. Bloquear ante destino ocupado sin procedencia, cambios de integridad, ausencia de salud, intentos incompletos, colisiones operacionales o tags desplazados.
7. Preparar **solo** el nuevo Product antes de cualquier intervención; revalidar antes de ejecutar.
8. Instalar el nuevo Product y comprobar que el estado objetivo completo puede verificarse sin modificar los cuatro artefactos conservados.

Los puntos 1–6 son los primeros incrementos de semántica/planificación. Los puntos 7–8 requieren mecanismos y pruebas adicionales; no se declaran realizados con solo tener un modelo.

## 2.1. SHA concreto indicado para account-service (seguimiento del 2026-12-03)

Hernán identificó expresamente **`a2eef3080964cf2c678e070295043894910aaa9d`** como el commit de `atom-dev-serviu/account-service` que interesa considerar. GitHub confirma que corresponde al `main` actual de ese repositorio. Su commit puntual (PR #39) añade `refrendacion.propuestas2@serviu.cl` como segundo analista de prueba para Propuestas, manteniendo las restricciones del seed de cuentas de test.

**Este SHA no es todavía el gitlink de Account Management Composition:** sus árboles actuales de `main`, al igual que Landing Composition, siguen fijando `8d3842f287e0c5cbf64f873097f38ca1f7625636`. Comparar ese pin con `a2eef308...` en el repositorio propietario arroja **34 commits por delante, 0 por detrás**. La diferencia acumulada incluye modificaciones de cuentas, verificación/autorización y archivos de migración SQL Server, por ejemplo `20261126120000_ExternalAccountsV1.cs` y `20261128150000_PaymentRequestReviewerSpecifications.cs`. **El último commit no representa la totalidad del cambio entre las dos revisiones.**

Dos escenarios deben permanecer diferenciados:

| Escenario | Resultado seguro del planificador |
| --- | --- |
| Compositions como están efectivamente fijadas en `main` | `4 × Conserve` + `1 × Install`, condicionado a evidencia de instalación e integridad |
| Objetivo hipotético de Account Management con `account-service@a2eef308...` y Landing ya instalado con `8d3842f2...` | `3 × Conserve` + `1 × Install` + `1 × Block` para Accounts; **no ejecutar actualización implícita** |

El segundo caso queda incorporado como prueba sintética del SHA **realmente solicitado**, no como afirmación de que la Composition propietaria ya lo referencie. Su tag de participante en la fixture es ficticio y **no acredita** un tag publicado ni un orden de versiones válido.

Para convertirlo en un `Update` admisible faltan como mínimo: cambio explícito y trazable del gitlink/versionado de la Composition objetivo; verificación de tags y commits propietarios; evidencia de preservación de los contratos de Landing; revisión de migraciones y datos de cuenta en el entorno de destino; y aprobación/observación operacional correspondiente. No se han realizado cambios a la Composition, base de datos ni instalaciones reales.

Referencias de inspección:
- [Commit solicitado de Account Service](https://github.com/atom-dev-serviu/account-service/commit/a2eef3080964cf2c678e070295043894910aaa9d)
- [Comparación pin de Landing → SHA solicitado](https://github.com/atom-dev-serviu/account-service/compare/8d3842f287e0c5cbf64f873097f38ca1f7625636...a2eef3080964cf2c678e070295043894910aaa9d)
- [Account Management Composition](https://github.com/atom-dev-serviu/account-management-composition/tree/main)

## 3. Límite operacional que no debe ocultarse

Los AppHosts son escenarios **Development/Testing desechables**, no contratos de publicación QA/PROD. En Account Management el AppHost enlaza `AccountManagement__LandingUrl` y configura `Landing__AccountManagementUrl` para navegación.

Aunque Landing conserve **exactamente el mismo binario**, la navegación al nuevo Product podría requerir una modificación explícita de configuración operacional de Landing, y según el mecanismo de recarga podría exigir reinicio. La compatibilidad de esos valores y la responsabilidad del operador no están demostradas por el solo gitlink. Publisher **no** debe alterar silenciosamente la configuración ni afirmar integración funcional completa basándose en cinco health checks.

No introducir una actualización ficticia de los cuatro participantes para resolver este problema de configuración. Registrar las obligaciones operacionales y solicitar evidencia específica cuando se requiera certificar el acceso desde Landing.

## 4. Identidad y evidencia

- **Estado objetivo:** Composition verificada, participante directo, tag/commit, topología y bindings autorizados.
- **Estado registrado:** intentos exitosos previamente emitidos por Publisher, con archivos y revisiones. La ausencia o corrupción del journal impide adoptar automáticamente una instalación no vacía.
- **Estado observado:** IIS/destino reales, integridad de archivos administrados, presencia de configuración del operador y salud; no equivale a una aprobación de migración SQL.
- **Identidad de instalación:** repositorio propietario + proyecto publicable relativo al participante + ambiente + IIS site/path + destino físico + pool + dirección. Composition y perfil no forman parte de la identidad.
- **Conservar:** identidad reconocida + mismo commit propietario + integridad/salud/configuración observadas. No producir efectos sobre ese Hosting.
- **Instalar:** no existe instalación registrada ni archivos en destino autorizado; destino nuevo se observa válido.
- **Actualizar:** requiere revisión explícita de compatibilidad y migraciones; un SHA mayor no existe como concepto, y un tag mayor no basta.
- **Bloquear:** evidencia insuficiente, contradicción, ocupación desconocida, interferencia entre Compositions o downgrade.

Los compromisos específicos de actualización de Endorsment permanecen **pendientes**. No se eliminan las restricciones históricas del primer corte para hacer pasar artificialmente el segundo.

## 5. Reconstrucción y checkpoint

- Rama: `infer/cut-02-differential-publication`
- Base: `main@f53349c5396af9eb47180dd8fcd5490845364e16`
- Inicio: dos modelos de Spaces y un contrato separado de observación en Evidence.
- Estado de las pruebas: consultar CI del PR y los laboratorios de este corte; una compilación/validación todavía no ejecutada **no cuenta** como aprobación.
- Próxima verificación concreta: prueba sintética de conservación de cuatro participantes y nueva instalación, más fallos cerrados en observaciones incompatibles.
- Operaciones excluidas: despliegue real, modificación de archivos de un operador, migración de BD y merge sin autorización.

## 6. Seguimiento de criterios

| Criterio | Estado en este checkpoint |
| --- | --- |
| DC01–DC06 | Modelo inicial en realización, sujeto a pruebas y observador |
| DC07 | Garantía objetivo: conservar no ejecuta preparación ni reinicio; verificación pendiente |
| DC08–DC15 | Pendientes de mecanismos y evidencias de ejecución |
| DC16 | Reorientado: primero Landing → Account Management; Endorsment como escenario posterior de actualización |

El cambio del caso conductor fue solicitado explícitamente después de descubrir la divergencia de commits en Endorsment. Este documento conserva esa trayectoria sin convertir la nueva selección en prueba de que ya exista una instalación operacional.

## 7. Incremento 08B — observación instalada real

Se agregó el [observador de instalación y su Feature](08b-read-only-installed-observation.md) en la rama del PR #2. Lee del journal existente únicamente la procedencia de intentos exitosos, observa archivos actualmente instalados, configuración sin leer valores efectivos y salud HTTP, y entrega evidencia a `DifferentialPublicationCandidate`. Se expone el comando `plan-diff` sin `--apply`.

Las pruebas de filesystem usan rutas temporales y artefactos sintéticos (en Windows); la observación de IIS sigue usando evidencia ficticia en esas pruebas. El laboratorio previo de IIS real del Corte 01 no acredita aún una instalación diferencial completa. Para el estado de compilación y tests consultar el CI del PR.

## 8. Incremento 08C — preparación selectiva

La primera preparación diferencial ya se modela separadamente de `PreparedComposition` (que exige topología completa). El nuevo `DifferentialPreparationScope` selecciona solo los cambios admitidos y rechaza `Block` global y casos sin trabajo. `PrepareDifferentialComposition` adquiere la Composition nuevamente y no ejecuta ningún restore/build si sus commits/topología/versiones difieren del plan; prepara exclusivamente `account-management-hosting` en el primer caso.

`StageDifferentialPreparation` vuelve a inspeccionar Composition, bindings, historial de intentos, IIS, integridad/salud instalada y hashes de artefactos, además de comprobar capacidad de disco observada para los seleccionados. La CLI expone **`prepare-diff`**, que deja únicamente artefactos nuevos en un workspace propio sin publicar a IIS. La ejecución permanece pendiente; la nueva configuración de navegación de Landing continúa siendo responsabilidad explícita del operador.

[Detalle de 08C y alcance de las pruebas](08c-selective-differential-preparation.md).

## 9. Incremento 08D — protocolo y journal diferencial

Se incorporó la máquina de estados `DifferentialPublicationAttempt`, separada de la de instalación inicial, y `DifferentialAttemptManifest`, que conserva las cinco identidades y permite archivos publicables solo para las operaciones `Install`. El primer protocolo ejecutable excluye por ahora `Update`. Una ejecución debe registrar intención de copia, verificación, handoff de configuración, arranque, salud, reverificación de los cuatro `Conserve`, limpieza del workspace y resultado terminal.

`FileDifferentialPublicationJournal` registra instantáneas `diff-attempt-*.json`, comparte el lock de admisión inicial y aplica compare-and-replace para cada evento. La lista y consulta de estos intentos se exponen por `publication diff list/status` sin permisos para editar eventos.

`ExecuteDifferentialInstallation` orquesta estas capacidades en Work, con pruebas sintéticas de éxito, errores antes/después del handoff, recuperación acotada e incertidumbre de journal. **No se ha conectado todavía un adapter real para copiar, iniciar o verificar la nueva aplicación en IIS**. La documentación completa está en [08D — admisión y protocolo diferencial](08d-differential-execution-journal.md).
