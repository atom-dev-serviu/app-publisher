# Architecture — App Publisher

Spaces defines domain semantics; Work defines Features and their algebras; Grounding realizes external capabilities; Hosting composes runtime and exposes Features. The initial Hosting is a console executable. A future desktop UI need not change the domain.

The four original template responsibilities remain. No extra CLI project, web server, private authentication package, database adapter or CRUD example is required. No domain Features or Spaces are defined in this bootstrap.

See [technology decision](../decisions/001-powershell-to-vslices-csharp.md), [first cut](../scope/cut-01-landing-initial-installation.md) and [verification](../development/verification-tiers.md).
