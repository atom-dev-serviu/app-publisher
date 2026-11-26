# Decisión 001 — Evolución de PowerShell hacia VSlices/C#

- Fecha: 2026-11-26
- Estado: dirección tecnológica acordada por Hernán y Limen; realización pendiente.
- Antecedente: [Levantamiento de Alcance — matriz de comportamientos](../behavior-matrix-review.md).

## Contexto y posición inicial

SERVIU Publisher nació como una automatización operacional de publicación .NET en servidores Windows: un script individual para restore, build, publish y deploy, y un segundo script para coordinar publicaciones mediante perfiles de Composition, tags Git y credenciales temporales. PowerShell era una elección proporcionada a ese alcance: permite invocar herramientas externas, administrar archivos e interactuar con IIS con poca infraestructura.

La primera realización de Publish.ps1 se integró en main mediante el [PR #1](https://github.com/atom-dev-serviu/serviu-publisher-legacy/pull/1). Su suite de humo fue ejecutada por Hernán en Windows y reportó éxito. Esa evidencia corresponde a publicación básica en destinos nuevos, Staging/Production, protección de destinos preexistentes y detección de fallos de compilación. No demuestra recuperación grupal, reemplazo de instalaciones activas ni integración con IIS.

## Evidencia que motivó la revisión

El Levantamiento de Alcance reveló que el problema no consiste solamente en ejecutar comandos, sino en conservar la coherencia de estados de software desplegado durante una transición coordinada.

| Presión descubierta | Referencia | Consecuencia para el diseño |
|---|---|---|
| El tag define el estado objetivo completo; se despliegan todos y solo los cambios necesarios | A01, A02, I02 | Comparar estado observado y objetivo; distinguir intención de acciones físicas. |
| Tags y commits de Composition y aplicaciones deben corresponder; la última versión de Composition tiene relevancia operacional | V01, V07, D01 | Representar identidad, procedencia, validación y políticas de versiones de forma explícita. |
| Servicios compartidos por múltiples Compositions | C01–C07 | Resolver relaciones y conflictos de versiones; la coordinación de varios objetivos es un caso pendiente de primera clase. |
| Preparación previa al despliegue y recuperación coordinada | F01–F08, F11–F13 | Distinguir fases, efectos, resultados y estados recuperables; conservar evidencia persistente. |
| Migraciones EF Core durante el arranque | I10, F12 | Recuperar binarios no equivale a recuperar datos ni funcionamiento; no prometer atomicidad que no se puede garantizar. |
| Cancelación segura, reintentos y diagnóstico | F09, F10, O01–O08 | Modelar transiciones, errores, decisiones y resultados comprobables. |
| Credenciales temporales, ambientes separados y configuración operacional | T01–T09, V09, I05 | Separar políticas de dominio de mecanismos externos y condiciones de ejecución. |

Estas presiones surgen del alcance revisado, no de una deficiencia observada de PowerShell durante las pruebas. Los escenarios pendientes conservan su condición; esta decisión no los resuelve ni los convierte en requisitos aprobados.

## Decisión

Evolucionar SERVIU Publisher hacia una aplicación CLI .NET realizada en C# con VSlices como orientación de modelado, organización y realización. La lógica que determina qué publicación es válida, qué transición se pretende, cómo se coordina y cómo se interpreta su resultado debe quedar representada explícitamente en el software, separada de las operaciones externas.

PowerShell puede mantenerse como mecanismo operacional para IIS u otras tareas de administración cuando aporte valor. No será el soporte principal de la lógica de dominio y coordinación. La CLI podrá invocar Git, .NET CLI, operaciones de filesystem y mecanismos de administración del servidor mediante fronteras explícitas.

Se prefiere una CLI local y ejecutable en el servidor, sin introducir por ahora un servicio permanente, API, plataforma distribuida ni base de datos relacional. La distribución autocontenida de la CLI es una opción; no elimina la necesidad del SDK requerido para compilar las aplicaciones publicadas.

## Por qué VSlices/C# y no ampliar los scripts

PowerShell permite implementar los comportamientos propuestos y dispone de tipos, clases, módulos y pruebas. El problema es de adecuación y coste de mantenimiento, no de imposibilidad técnica.

C# ofrece comprobación estática, tipos explícitos, refactorización y mecanismos de composición y cancelación que facilitan expresar y examinar invariantes y transiciones complejas. VSlices aporta una orientación para preservar continuidad entre intención, modelado, organización de responsabilidades y realización verificable. No se adopta por pertenencia al ecosistema, sino porque el alcance revela un dominio que amerita esa continuidad.

La elección no garantiza por sí misma seguridad, atomicidad ni corrección. Estas propiedades deben demostrarse mediante modelos, pruebas y evidencia operacional.

## Alternativas consideradas

- Mantener todo en PowerShell: adecuado para automatización simple y menor esfuerzo inicial, pero exige organizar manualmente una complejidad de dominio creciente.
- CLI VSlices/C# con adaptadores operacionales: alternativa escogida; facilita representar políticas y estados, conserva herramientas existentes y permite verificación independiente.
- Plataforma centralizada de despliegue: no justificada por las necesidades actuales; introduce infraestructura y responsabilidades adicionales.

## Continuidad con la realización anterior

Conservar Publish.ps1 y tests/Smoke.ps1 como realización inicial, herramienta básica y evidencia de regresión. No reescribir retrospectivamente la elección inicial como un error. La separación entre publicación individual y coordinación de Compositions conserva valor semántico aunque su realización deje de consistir en dos scripts PowerShell.

El siguiente paso es el modelado del problema a partir del Levantamiento de Alcance, no traducir línea por línea los scripts a C#. La estructura concreta de solución, slices, tipos, dependencias de VSlices Framework, persistencia e interfaces se decidirá posteriormente conforme a las necesidades y superficies propietarias.

## Límites y seguimiento

No se resuelven aquí las políticas de servicios compartidos, reparación, downgrade, migraciones, concurrencia o transición coordinada. Se mantienen los issues [#2](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/2), [#3](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/3) y [#4](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/4).

Este documento registra la evolución de una decisión tecnológica sustentada en evidencia de alcance. No constituye un modelo de dominio definitivo, una arquitectura detallada ni una migración ejecutada.
