# Increment 02B/03B — Verified source inspection

A read-only tagged inspection rechecks the selected latest Composition tag and verifies both its tag object and commit during checkout. Each recursive gitlink is fetched by the exact pinned commit, never by main or latest. AppHost is inspected statically. The workspace is isolated and cleaned without traversing links.

## Versioned participant declarations

Provisional format in the root of the tagged Composition:

```json
{
  "participants": {
    "services/example-service": "v0.1",
    "products/example-product": "v0.3"
  }
}
```

The map records the *explicit* tags of application-owning direct gitlinks; it is not an alternate inventory. AppHost still determines which apps participate, and gitlinks still determine the pinned commit. Missing, extra or conflicting declarations reject the inspection. A participant tag need not be latest. Nested gitlinks are verified at pinned commits and recorded as sources. This manifest is a realization decision for an unresolved mechanism in D01; actual target owners must adopt it before the first real tagged inspection.

## Modeling report

- RepositoryRelativePath and GitTagReference are references to external identities; portable gitlink naming and safe exact ref syntax are provisional restrictions.
- SourceRevision validates observed checkout vs expected pin; ParticipantRevision validates explicit tag target vs direct pin; VersionedComposition ensures root observation matches resolved tag and the tag declarations cover all application owners, no extra or missing entries.
- InspectTaggedComposition composes ResolvePublicationTag and a minimal read-only inspection capability. Success means source/topology verification, not a deployment plan, build, health or compatibility certification.
- Grounding scopes credentials to HTTPS GitHub, forbids other protocols and redirects, disables inherited config/hooks and recursive automatic fetch, validates paths and explicit HTTPS gitlink URLs, and rejects cross-owner sources in this supported cut. The selected root owner is a provisional authorization boundary, not a universal policy. Local remote overrides exist only for public fixture code. Safety limits: 16 levels / 256 gitlinks. No automatic PAT revocation. No historical tag immutability guarantee yet.
- Raw GitHub fetch-by-SHA may reject unavailable commits. Fail rather than switch versions. Project executability and remote availability at build time are separate concerns.
- Public real Git fixture covers exact root annotated tag, explicit older participant tag, nested pinned dependency, mismatch, and stale root tag. CI pending. No real private target checkout or production execution.

No verified conceptual contradiction identified. The manifest and same-owner policy remain explicit realization choices, open to revision from actual evidence.
