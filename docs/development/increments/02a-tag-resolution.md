# Increment 02A — Resolve observed publication tags

Requirements: A04, V01, V02, D01 (partial), T03, O01. No checkout or deployment.

## Modeling report

| Category | Concept | Finding / decision |
|---|---|---|
| Provisional | PublicationTag | Eligible stable tags are numeric vMAJOR.MINOR[.PATCH] (Int32 components, no leading zeros). Version ordering is numeric, not lexicographic. Pre-release tags are excluded, not promoted; this is a candidate policy pending the general V01 discussion. Equivalent highest aliases are ambiguous and rejected. |
| External authority | GitObjectReference | 40/64 hex digits are accepted (nonzero); Git owns identity. An observed peeled object is not yet a verified commit. |
| Evidence | ResolvedPublicationTag | Pure selection from a concrete observation: reject unknown, outdated, ambiguous or malformed target. Tag identity includes exact spelling, not just numerical precedence. Tag moves across observations require persisted evidence and are not yet implemented. |
| Feature | ResolvePublicationTag | Owns minimal profile-read and tag-read capability views; invokes GetProfile as child effect. Missing profile prevents Git access. Response is a resolved tag, not publication authorization. |
| Grounding | GitTagReader | Real Git ls-remote, scoped HTTPS auth header only for github.com, isolated config, no shell, no inherited credential helper, 60s timeout, no stderr disclosure. PAT via stdin is a provisional safe input mechanism; it is not automatically revoked. Privileged local processes may inspect child environment. |
| Verification | Local fixture | Real lightweight and annotated tags; no private access. CI pending. |

No verified conceptual contradictions identified. Tag signature/trust policy, source authorization for submodules, tag immutability history, checkout/object type validation, participant tags, and secure NuGet are still pending. No claim of complete increment 02.
