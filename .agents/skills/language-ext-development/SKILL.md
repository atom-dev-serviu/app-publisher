---
name: language-ext-development
description: >-
  Descubrir la Skill canónica de LanguageExt v5 al implementar o revisar
  Fin, Option, Either, IO, Eff, OptionT, LINQ y composición funcional en
  template-service. Consultar el Framework propietario y las firmas reales
  de la versión instalada antes de modificar C#.
---

# Entrada local de descubrimiento — LanguageExt

Esta entrada permite descubrir la Skill en los repositorios generados desde
`template-service`. **No es una copia ni una reimplementación** de sus reglas.

## Carga requerida

1. Abrir la [Skill canónica language-ext-development](https://github.com/vslices/framework/blob/master/.agents/skills/language-ext-development/SKILL.md).
2. Seguir desde esa entrada las referencias aplicables del **mismo commit o tag** del Framework consultado, entre ellas [fin-composition.md](https://github.com/vslices/framework/blob/master/.agents/skills/language-ext-development/references/fin-composition.md), [optiont-effects.md](https://github.com/vslices/framework/blob/master/.agents/skills/language-ext-development/references/optiont-effects.md) y [v5-operators.md](https://github.com/vslices/framework/blob/master/.agents/skills/language-ext-development/references/v5-operators.md).
3. Verificar las versiones efectivas de LanguageExt y VSlices en los proyectos y las firmas disponibles. Si el contrato instalado difiere de la documentación en `master`, registrar la diferencia y no atribuir compatibilidad sin pruebas.
4. Aplicar las instrucciones operacionales de [AGENTS.md](../../../AGENTS.md) y las decisiones del servicio, sin convertirlas en reglas del Framework.

## Límites

- Esta entrada es solo un **mecanismo de descubrimiento**; no sustituye la Skill propietaria.
- No copiar sus referencias ni introducir gitlinks o submódulos para obtenerla.
- Si no es posible consultar Framework, señalarlo expresamente y no afirmar que se cargó la Skill.
- Para cambios en Spaces y Features, cargar además sus Skills correspondientes cuando proceda.
