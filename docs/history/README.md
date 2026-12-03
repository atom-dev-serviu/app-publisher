# Continuidad desde PowerShell

El repositorio anterior es [serviu-publisher-legacy](https://github.com/atom-dev-serviu/serviu-publisher-legacy) (ID 1472606926). Este repositorio (ID 1472834677) es la nueva realización desde el template de Atom-Dev.

Se preservaron la [matriz](../behavior-matrix-review.md), la [decisión tecnológica](../decisions/001-powershell-to-vslices-csharp.md), el [corte 01](../scope/cut-01-landing-initial-installation.md) y el [README inicial](powershell-initial-readme.md). Las referencias a PR e issues históricos se corrigieron para apuntar al repositorio renombrado. No se alteraron sus estados de decisión. El legacy conserva sus scripts, pruebas e historial; no se eliminan.

Los issues históricos [#2](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/2), [#3](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/3) y [#4](https://github.com/atom-dev-serviu/serviu-publisher-legacy/issues/4) permanecen como referencias de trabajo pendiente.

El bootstrap CLI no implementa publicación ni el modelo de dominio. La plantilla de servicio permanece como referencia transitoria; su CRUD, HTTP, autenticación y persistencia no se adoptan como requisitos del Publisher.
