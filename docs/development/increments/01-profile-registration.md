# Increment 01 — Profile registration

Scope A03/A04/D05 and cut 01. This realization registers a named source, reads/lists it and rejects duplicate creation and unknown required reads. It does not assert that an environment can be deployed to.

## Modeling report — Spaces

| Category | Concept | Evidence and consequence |
|---|---|---|
| Provisional decision | ProfileName | Lowercase ASCII slug, 80 characters max, starts with letter. Needed for deterministic local keys and safe file names; no claim this is an organizational naming policy. |
| External authority | RepositoryReference | GitHub owner/name only, case-insensitive canonical representation, no credential URL. Existence and tag resolution require effects and are not implied by Transform. |
| Unspecified | Profile | Operational environment variants, destination mappings and update policy remain to be derived from the planning case. Registration is not a validated publication profile. |
| Equality | Profile | Value equality over name and repository; uniqueness is scoped to name in the registry, not full equality. |
| Verification | Spaces | Positive/negative construction, equality and structural laws included; results depend on CI for this commit. |

No verified conceptual contradiction identified. No invented lifecycle or Evolvable trait.

## Modeling report — Features

CreateProfile owns create-only behavior, GetProfile requires presence, ListProfiles permits empty result. Each declares its own nested Algebra, Request and Response, and a private UnsafeAccessor factory. ProfileAlgebra realizes the three capability views; FileProfileRegistry implements atomic non-overwriting file publication using temporary file and move on the same volume. No transaction across registrations or claim of guaranteed crash durability. Failure of creation and missing required read are Eff failures, not successful responses. The CLI parses input and interprets results, no direct persistence. Tests cover deferred execution, duplicate, missing and cross-runtime registration. No deployment effects.

Skills consulted: canonical Spaces, Feature and LanguageExt entries and references for equality, external references, Fin composition, modules/algebras, modeling reports, effect composition. Contracts checked against Framework v0.6.0-preview.2; LanguageExt.Core 5.0.0-beta-78. CI results pending for this commit.

Remaining in increment: operational environment configuration and validation, update semantics. These are not silently treated as implemented. No private dependencies.
