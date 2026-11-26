---
name: vslices-spaces-development
description: >-
  Desarrollar, revisar o modificar Spaces semanticos de VSlices en template-service.
  Aplicar al crear valores, identidades, invariantes, selecciones MaintainedSpace,
  igualdad DiscreteSpace, construcciones Transformable o estados Evolvable.
---

# Enlace a la Skill propietaria de VSlices

Esta es una **entrada local de descubrimiento**, no una copia de las instrucciones ni una implementacion alternativa.

## Carga requerida

1. Leer la Skill canonica completa en:
   https://github.com/vslices/framework/blob/master/.agents/skills/vslices-spaces-development/SKILL.md
2. Seguir desde alli las referencias relevantes de la Skill en el **mismo commit o revision** del Framework consultado. Los enlaces relativos de la Skill apuntan a:
   `https://github.com/vslices/framework/tree/master/.agents/skills/vslices-spaces-development/references/`
   Entre ellas se encuentran las guias de `discrete-space.md`, `maintained-space.md`, `evolvable.md`, `type-ordering.md`, `discriminated-unions.md`, `semantic-projections.md` y `modeling-report.md`.
3. Consultar tambien los contratos **del paquete VSlices realmente instalado** en template-service. Cuando difieran de `master`, no afirmar compatibilidad ni sustituir silenciosamente contratos: documentar la discrepancia y resolverla antes de implementar.
4. Aplicar las decisiones especificas de este repositorio en `AGENTS.md`, `docs/development/idiomatic-vslices.md` y `docs/development/idiomatic-serviu.md`, sin atribuirles autoridad para redefinir Framework.

## Limites de esta entrada

- **No es una copia autocontenida:** requiere acceso al repositorio `vslices/framework`. Si no es accesible, declarar el impedimento; no inventar reglas ni dar por cargada la Skill.
- No introducir submodulos, gitlinks o duplicaciones de la guia propietaria.
- El descubrimiento local es una ayuda para agentes que inspeccionan `.agents/skills/`; no se garantiza que todo runtime de agentes detecte automaticamente la entrada. `AGENTS.md` exige su consulta explicitamente al trabajar sobre Spaces.
