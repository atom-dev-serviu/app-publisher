---
name: vslices-feature-development
description: >-
  Descubrir la Skill canónica para implementar y revisar Features de VSlices
  Work en template-service: módulos, Algebras, Request, Response, validaciones
  contextuales y composición Eff/IO. Consultarla al crear o modificar
  operaciones, capacidades o tests de Features.
---

# Entrada local de descubrimiento — VSlices Features

Esta entrada remite al contrato propietario de Features en Framework.
**No reproduce ni redefine** las instrucciones de la Skill canónica.

## Carga requerida

1. Leer la [Skill canónica vslices-feature-development](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-feature-development/SKILL.md).
2. Consultar las referencias pertinentes del **mismo commit o tag**: [módulos y Algebras](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-feature-development/references/modules-and-algebras.md), [validación de Features](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-feature-development/references/feature-validation.md), [composición de efectos](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-feature-development/references/effect-composition.md) y [reporte de modelado](https://github.com/vslices/framework/blob/master/.agents/skills/vslices-feature-development/references/feature-modeling-report.md); cargar las demás referencias cuando el problema lo requiera.
3. Contrastar el contrato real de `VSlices.Work` instalado con la fuente de Framework elegida y ejecutar las Laws y regresiones del consumidor. No asumir equivalencia entre el último `master` y el paquete instalado.
4. Leer [AGENTS.md](../../../AGENTS.md) y las guías de desarrollo locales para la composición y los límites específicos de este servicio, sin darles autoridad para modificar los contratos del Framework.

## Límites

- Entrada local de descubrimiento, **no una Skill alternativa o autocontenida**.
- No incorporar copias de referencias, submódulos ni implementación del Framework.
- Si la Skill propietaria no es accesible, registrar esa limitación; no fingir su carga.
- Si se modifican Spaces o composición funcional de LanguageExt, consultar también sus Skills respectivas.
