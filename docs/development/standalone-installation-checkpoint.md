# App Publisher Standalone — implementation checkpoint

Status: **incremental, read-only preview**. This document describes the actual implementation on the PR branch, not a claim of complete initial installation.

## Boundary

The new path uses neither a registered \`Profile\` nor a persisted binding registry. The composition repository and tag are resolved by \`InspectCompositionSource\`, including pinned source observations. \`StandaloneInstallationPlan\` derives each IIS site/pool and physical directory from the verified owning participant repository short name. Operator parameters are \`Environment\`, \`--root\`, \`--first-port\`, optional \`--github-gcm\`, and optional localhost HTTPS certificate thumbprint.

\`\`\`powershell
.\app-publisher.exe install atom-dev-serviu/landing-composition v1.0.0.0-preview.1 Staging --root "D:\Serviu\Publishing" --first-port 45100 --github-gcm
\`\`\`

The \`install\` command currently **previews only**. It does not accept \`--apply\`. Do not use the preview as evidence that an installation was performed or that the host is safe for publication.

## Read-only evidence

\`StandaloneIisInspector\` invokes an embedded, fixed PowerShell script, inspects IIS configuration and physical directories, and parses the installed version manifest if one exists. \`StandaloneCoincidence\` classifies:

| IIS site | Directory | Classification | Action |
|---|---|---|---|
| Absent | Absent | \`CreationCandidate\` | Candidate only |
| Present | Present, matching authoritative evidence | \`ExistingInstallationCandidate\` | Recognize, never update |
| Absent | Present | \`MissingIisSite\` | Reject |
| Present | Absent | \`MissingDeploymentDirectory\` | Reject |
| Present | Present but inconsistent | \`FalseCoincidence\` | Reject |

A site name is not proof of installation identity. Existing installations require matching IIS physical path, dedicated pool, bindings, no foreign applications, and a readable schema-versioned, installation-verified manifest for the correct owning repository. The existing-version recognition is **not** a cryptographic proof of directory contents.

## Source of authority and outstanding work

Composition and participant gitlinks determine artifact identity and topology. IIS and the filesystem provide installation evidence. Manifests will record version/provenance, but no installation manifests are written by the preview. The journal remains a separate required future implementation at \`ROOT\.publisher\attempts\`, outside served directories.

Incomplete implementation tasks:

1. Standalone initial provisioning after fresh preflight with a durable journal and exclusive admission.
2. Reproducible artifact staging, environment configuration handoff, final health verification, and verified installed version manifests.
3. Tests for interruption, restart, concurrency, certificate usage, resource ownership and manifest integrity.
4. Real Windows/IIS E2E of the complete standalone installation path, CI results, reviewed downloadable executable.
5. Explicit non-loopback binding/hostname strategy where independently required; initial preview is loopback only.

Existing \`profile\`, \`lab bootstrap\` and \`publish\` commands have not been migrated or removed. The legacy PR #8 is independent. No Serviu IIS server, database, certificate store or production settings should be altered by this branch.
