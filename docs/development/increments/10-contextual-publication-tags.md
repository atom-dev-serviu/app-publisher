# Four-part contextual publication tags

Correction to Cut 01, independent of differential deployment. Operator convention: vMAJOR.MINOR.REVISION.PATCH with optional -CONTEXT.NUMBER. Major is generational reconstruction; Minor continuous or specific improvements; Revision behavior-preserving refactoring; Patch fixes. Context is an optional maturation qualifier and Number tracks advances within it.

## Modeling report

- Confirmed mismatch: old PublicationTag accepted only two/three-part stable tags, while the real Landing release is v1.0.0.0-preview.1 at 3b9a4342a22cc2427953ce8d1419b2043f9b92f4.
- Exact Git tag spelling and precedence are distinct. Legacy two/three-part stable spelling remains valid; missing numeric components compare as zero. Equal highest distinct aliases remain ambiguous. No journal or participant-tag identity rewrite.
- Keep the existing validated PublicationTag Space and its installed trait contract (VSlices.Spaces 0.6.0-preview.2). The four-part Version backing is reused, with an optional context pair, not a new maintained closed catalog.
- Defaults pending general convention ratification: nonnegative Int32 components, canonical no-leading-zero decimal numbers, lowercase ASCII context names (letters/digits and internal hyphens), number zero permitted. Core precedence is numeric Major/Minor/Revision/Patch. At equal core stable supersedes contextual; same context ordered numerically; known preview, beta, rc sequence; unknown distinct contexts incomparable. Multiple maximal candidates fail closed. No arbitrary lexical ordering. No environment-specific eligibility restriction was requested or implemented.
- GitTagReference for explicitly pinned participants remains unchanged: the exact tag and commit are verified, not the participant's latest version. Latest Composition rule and tag-movement checks remain.
- Scope: no tag creation, deployment, update semantics, automatic downgrade or production authorization change.
- Tests cover canonical/legacy syntax, numeric and context precedence, invalid syntax/overflow, unknown-context ambiguity, aliases, and real annotated Composition checkout with explicitly pinned nonlatest participant preview and mismatch rejection. CI pending. No actual Landing installation claimed.

Source: operator convention and prior 02A model; canonical VSlices Spaces skill consulted. Installed package API verification by compilation and structural laws remains pending.
