# App Publisher

Read [README](README.md), [scope](docs/behavior-matrix-review.md), [first cut](docs/scope/cut-01-landing-initial-installation.md), [architecture](docs/architecture/README.md) and [idiomatic VSlices](docs/development/idiomatic-vslices.md).

Preserve Spaces <- Work <- Grounding <- Hosting. CLI is the initial Hosting realization; don't create a separate CLI project merely because transport changes. Hosting binds inputs and presents results; domain operations belong to Work, semantics to Spaces, external effects to Grounding.

Before introducing Spaces consult the local entry .agents/skills/vslices-spaces-development/SKILL.md and canonical upstream references. Before introducing Features consult .agents/skills/vslices-feature-development/SKILL.md and language-ext-development/SKILL.md. Verify installed contracts before use. Preserve FM001–FM011 (FM007 retired), SM008 and the Eff failure channel; do not fabricate CRUD or persistence requirements. Each Feature owns its nested Algebra and Request/Response. Use actual modeling laws and behavioral tests; empty definitions are not proof of model correctness.

Public reproducibility: all build dependencies must be publicly accessible. No Atom-Dev private packages, feeds, CI secrets or private checkout dependencies. Runtime credentials for target applications are distinct from building Publisher. Never commit or print secrets. Do not run real deployments from CI. Use synthetic fixtures only.

Work on branches and PRs. Run restore/build/tests and publish smoke, record actual results. No claim of IIS verification without a real Windows/IIS test. Preserve historical scope and decisions; unresolved proposals remain unresolved.
