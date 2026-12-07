# App Publisher

Public application publication tool, developed in C# using VSlices. The first use case is the coordinated initial installation of a Composition on prepared Windows/IIS infrastructure. This checkpoint implements reproducible build, profile registration, version/source inspection, read-only installation planning and complete artifact preparation. **Manual file publication and coordinated local loopback IIS publication are available. No SQL operation is exposed.** Optional local laboratory bootstrap can create new empty IIS resources.

## Build and execute

```sh
dotnet restore Publisher.sln --configfile NuGet.Config
dotnet build Publisher.sln -c Release --no-restore
dotnet run --project tests/Publisher.RegressionTests -c Release --no-build
dotnet publish src/Publisher.Hosting -c Release --no-build -o artifacts/publisher
dotnet artifacts/publisher/app-publisher.dll --help
```

The successful Windows verification job uploads a self-contained Windows x64 single-file laboratory package, `app-publisher-windows-lab`, including app-publisher.exe and a source/run/file-hash inventory. The bundled .NET runtime uses JIT; the SDK remains required for target builds. Download from the corresponding Actions run and extract the whole archive. This is an unsigned test artifact, not a release or deployment certificate. It is uploaded only after the Windows/IIS tests pass and retained for seven days.

Requires .NET 10 SDK and Git for source operations. All Publisher build dependencies resolve from NuGet.org; no organizational feed or credentials are required. Target builds may require separately provisioned NuGet access. The CI uses synthetic repositories and applications, never private sources or target credentials.

## Current CLI

Use `dotnet artifacts/publisher/app-publisher.dll` in place of `app-publisher` if no executable alias is configured.

| Command | Current behavior |
|---|---|
| `scope` | Reports the first-cut boundary. |
| `profile create NAME OWNER/REPO ENV [ENV]` | Registers a repository profile with at least one explicitly selected environment. |
| `profile generate NAME OWNER/REPO TAG CONFIG [--github-token-stdin | --github-gcm] [--apply]` | Generates complete environment-specific bindings from verified source, defaults and explicit overrides; preview unless applied. No IIS changes. |
| `profile get NAME` / `profile list` | Reads registered profiles. |
| `profile bind NAME ENV RESOURCE SITE VIRTUAL_PATH BASE_ADDRESS PHYSICAL_PATH POOL` | Records an authorized IIS application, URL, physical destination and pool in the selected environment. |
| `profile bindings NAME ENV` | Reads configured associations. |
| `version resolve PROFILE TAG` | Resolves the selected latest eligible Composition tag. |
| `composition inspect DIRECTORY` | Inspects supported AppHost declarations from a local directory; no revision verification. |
| `composition inspect-tag PROFILE TAG` | Verifies the tagged source, participant tags, recursive gitlinks and topology. |
| `host check PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--absolve-iis-status]` | Read-only candidate planning plus host module/runtime, pool and directory-access observation. |
| `configuration generate PROFILE TAG ENV [--github-token-stdin | --github-gcm]` | Creates null-only local appsettings templates from the verified source declaration. No build, IIS or SQL effects; never overwrites an existing template directory. |
| `publication list` | Lists local recorded attempts, including unresolved operations; no mutation or liveness claim. |
| `publication status ATTEMPT_ID` | Reads persisted attempt evidence; no arbitrary event-writing command. |
| `publication diff list` / `publication diff status ATTEMPT_ID` | Read-only inspection of the legacy differential journal; separate from Standalone. |
| `plan-diff PROFILE TAG ENV [--github-token-stdin]` | Legacy profile-driven differential plan; read only; not a Standalone installation preview. |
| `prepare-diff PROFILE TAG ENV --github-token-stdin --nuget-credentials-stdin SOURCE` | Legacy profile-driven selective build/stage; requires explicit repository fine-grained PAT and separate packages PAT; does not install into IIS. |
| `plan PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--absolve-iis-status]` | Inspects prepared local IIS resources without modifying them; returns a candidate, not authorization. |
| `prepare PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]...` | Obtains a fresh verified source, restores, builds and publishes all applications to a temporary workspace, with artifact digests. |
| `stage PROFILE TAG ENV [--github-token-stdin | --github-gcm] [--absolve-iis-status] [--nuget-credentials-stdin SOURCE]...` | Combines planning and preparation, re-observes the targets and rechecks artifact hashes and observed aggregate file-byte capacity. No deployment. |
| `publish PROFILE TAG ENV --apply [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]...` | Coordinated initial local loopback IIS installation, after interactive owner configuration confirmation. |
| `publish PROFILE TAG ENV --absolve-iis-status --apply [--github-token-stdin | --github-gcm] [--nuget-credentials-stdin SOURCE]...` | First file publication to authorized empty directories with null-only appsettings; no IIS operations or health certification. |
| `lab bootstrap NAME OWNER/REPO TAG NEW_ROOT FIRST_PORT [--https-certificate-thumbprint=THUMBPRINT] [--github-token-stdin | --github-gcm] [--apply]` | Fetches and verifies the tagged Composition in a fresh private workspace; previews a new local Staging profile and its empty IIS sites/pools. Explicit `--apply` creates them and registers bindings; no app deployment. |

ENV is explicitly `Staging` or `Production`. `plan` and `stage` need local Windows/IIS; other commands are cross-platform. GitHub source commands accept an optional `--github-token-stdin` for a short-lived fine-grained read token supplied by the operator. Never put a token in CLI arguments, a profile or source control. The token is not minted or automatically revoked by Publisher. With this flag, an interactive terminal reads the token without echo; redirected input is read from stdin. Do not put a literal token in shell history. Profile storage defaults to the current user's LocalApplicationData/AppPublisher/profiles. Profile/binding creation is non-overwriting at this checkpoint.

### Profiles and authorized destinations

A profile requires at least one of Staging or Production, not both. Only explicitly selected environment files are created. For example, a Production-only server:

```powershell
app-publisher profile create demo example/composition Production
app-publisher profile bind demo Production app-a "Example Site" "/app-a" "https://portal.example.invalid/app-a" "D:\\Applications\\AppA" "ExamplePool"
app-publisher profile bindings demo Production
```

Profile files live under the current user's LocalApplicationData/AppPublisher/profiles:

```text
profile-demo/
  profile.json
  production.json
```

An environment file stores explicit per-application authorized destinations (including physical path and pool), not secrets. The operator may assemble its bindings incrementally; only exact coverage of a discovered Composition is sufficient for planning. There is no environment fallback, implicit creation or requirement to have the other environment. IIS observation must match the stored target; it does not grant permission to publish to a newly observed directory. The local bootstrap creates only Staging and records the derived physical paths/pools. Manual per-resource binding permits existing HTTPS/DNS URLs; the [defaults/overrides generator](docs/development/increments/01e-profile-generation.md) materializes complete explicit mappings without changing IIS, DNS or TLS configuration. The local bootstrap can optionally create dedicated HTTPS bindings using a previously installed and trusted localhost certificate; certificate creation and trust administration remain external.

Old flat profile registrations are rejected instead of silently trusting observed IIS configuration. Back up and explicitly recreate/migrate them with the authorized destinations. There is no automatic migration, removal or environment-add/update command in this checkpoint.

### Read-only prerequisites and journal

See [host diagnostics](docs/development/increments/04b-host-and-sql-prerequisites.md). SQL availability, initial database state and credentials belong to the environment owner; Publisher does not connect to SQL or receive connection strings. The [configuration template generator](docs/development/increments/04c-operational-configuration.md) creates null-only appsettings files from a versioned source declaration. The environment owner fills and validates the effective values. The [owner-managed configuration handoff](docs/development/increments/06b-owner-configuration-handoff.md) is part of the coordinated local installation. The [publication attempt journal](docs/development/increments/07a-publication-journal.md) preserves staged evidence and enforces event continuity. Manual file publication is exposed with explicit IIS absolution. Coordinated local loopback IIS publication requires interactive owner configuration confirmation. The [staged prerequisite check](docs/development/increments/04e-artifact-runtime-compatibility.md) checks host and actual Hosting runtime metadata. Work coordinates journaled installation effects on dedicated local root sites; it does not configure application secrets or SQL.

### Prepare a local IIS laboratory

No manual source checkout or configured GitHub login is required. See [local laboratory bootstrap](docs/development/increments/01c-local-laboratory-bootstrap.md) for preview/apply usage and prerequisites. This is optional and restricted to new local Staging resources, not provisioning in SERVIU.

### Laboratory IIS site and pool names

For newly bootstrapped laboratories, IIS site and application pool names use the short name of the **verified application-owning GitHub repository** (for example `account-service`, `folder-service`, `identity-service` and `landing-product`), without the laboratory profile or AppHost resource prefix. The full owner/repository identity and pinned commit remain in the verified Composition; the IIS name is only a local label. A repository can own several Hosting applications, and two GitHub owners can use the same short repository name: Publisher **rejects those collisions** rather than silently aliasing, overwriting or reusing IIS sites. Repository names containing characters outside lowercase letters, digits and hyphens, or exceeding 64 characters, are rejected for this bootstrap mode. The empty-root requirement, fixed loopback addresses, dedicated pools and other IIS provisioning safety checks remain in effect.

**Existing laboratories are not renamed, reused or migrated by this change.** Their persisted profile bindings still point to the previously created IIS sites/pools. Do not rename those IIS resources manually while they are bound: preflight and publish require exact agreement between IIS and the profile. To adopt new names, use a separately authorized fresh laboratory profile/root/ports or design an explicit audited rename/migration operation, with a backup and rollback plan.

### Source convention (provisional)

The Composition tag must be the latest eligible tag: `vMAJOR.MINOR.REVISION.PATCH` with optional `-CONTEXT.NUMBER`. Numeric segments and context numbers are nonnegative Int32 values without leading zeros. Legacy two/three-part stable tags remain accepted, with missing components zero for precedence; equivalent distinct latest spellings are ambiguous. At equal numeric core, stable supersedes contextual versions, numbers order within the same context, and preview < beta < rc is the provisional recognized sequence. Other distinct contexts at equal core are incomparable and an ambiguous latest selection fails. The newest numeric core wins regardless of context. No environment-specific release policy is introduced. A participant may intentionally be on an earlier tag than its own latest. The explicit application-owning participant tag map is read from a versioned `publication-tags.json` at the Composition root:

```json
{
  "participants": {
    "services/example-service": "v0.1",
    "products/example-product": "v0.3"
  }
}
```

This map is not an application inventory. AppHost project references and direct `AddProject<T>` declarations identify the applications and their health routes/dependencies; Git gitlinks identify the pinned commits. Publisher requires each participant tag to resolve to its gitlink and verifies recursive pins. Dynamic or ambiguous AppHost declarations fail closed. The supported first-cut source boundary is explicit HTTPS GitHub repositories in the same owner. A target owner must adopt the manifest and tag convention before publication of the real Composition can be verified.

Preparation executes trusted target build code; Git configuration isolation is not a sandbox for MSBuild or application code. A successful preparation or staging retains the workspace for examination; failures during preparation can also retain it for diagnosis. Do not point a cleanup tool at arbitrary directories.

## Corte 02 — Standalone differential publication

The primary operator command remains `install OWNER/REPO TAG ENV --root ROOT --first-port PORT [--apply]`. It now evaluates verified source and IIS twice to decide which application owners need **Install** and which may be **Conserve** across distinct Compositions. The first successful Standalone journal and each original installed manifest retain their provenance; no profile/binding registration or attempt migration is required.

For Landing → Account Management, shared participant commits, site names, dedicated pools, original ports, directories and installed manifests must match exactly. **Only a new application gets a build/publish, new site/pool, configuration handoff, startup and manifest**. Ports already used by verified conserved sites remain reserved, so an added owner cannot shift them. A conflicting IIS target, missing successful journal, version/commit drift, unsupported upgrade or non-loopback binding **blocks** apply. An all-conserved plan is a preview no-op, not a reinstall. Standalone `ROOT\\.publisher\\attempts` remains the exclusive journal: the differential attempt records `ConservedVerified` for previously installed sites and only `CopyStarted` for the selected site.

This does **not** adopt existing sites by name alone. The original Standalone schema 1 installation carries source/tag provenance and successful journal evidence, but not a complete historical artifact-digest manifest. During selective installation Publisher snapshots hashes of **non-configuration** files of conserved sites, observes health and ownership before and after, and verifies that their contents did not change during the attempt; it does not claim proof of their original compiled bytes. It neither reads operator-managed appsettings values nor touches SQL. Any uncertain post-admission operation remains journaled and requires operator intervention; no automatic rollback.

The earlier profile-driven experimental `plan-diff`, `prepare-diff`, `publication diff list/status` and their separate legacy differential journal are retained for historical investigation, **not** used by Standalone. Consult [08E — Standalone reconciliation](docs/development/increments/08e-standalone-differential-reconciliation.md), [08D historical protocol](docs/development/increments/08d-differential-execution-journal.md) and the [Standalone runbook](docs/development/standalone-installation-runbook.md).

## Scope and evidence

- [Scope elicitation](docs/behavior-matrix-review.md)
- [Technology decision](docs/decisions/001-powershell-to-vslices-csharp.md)
- [First cut](docs/scope/cut-01-landing-initial-installation.md)
- [History](docs/history/README.md)
- [Increment checkpoint and verified CI](docs/development/increments/README.md)
- [Architecture](docs/architecture/README.md)

The CLI is a Hosting realization, not a separate domain or project. Spaces, Work, Grounding and Hosting preserve the template's dependency direction. Desktop UI is a possible future realization. No private Authentication packages or service deployment workflows are required.

## Remaining first-cut work

General operational installation against prepared IIS (the initial fixture-only execution is implemented), integrated prerequisite evidence (operator-managed appsettings handoff, per-artifact runtime compatibility and final permissions), binding operational execution to the authorized target identity, crash reconciliation and production-safe bounded recovery/cancellation, health verification of the real Landing composition and installed-state evidence. The laboratory is local to the operator; CI results do not establish that it is configured, that migrations are reversible or that Landing is operational.

### Explicit IIS status absolution

See [04D](docs/development/increments/04d-iis-status-absolution.md). Strict host/plan/stage reject missing IIS evidence and suggest `--absolve-iis-status` for IIS-only failures. The flag uses actual physical destination evidence, not fabricated IIS observations, and warns that IIS configuration, startup and health remain manual. The file-only `publish` modality requires both the flag and `--apply`; copies only to preauthorized existing empty unlinked paths and generates null-only environment settings from the versioned declaration. Ensure targets are offline and unused before invoking. FilesPublished is not Succeeded. No SQL connection or inspection. General IIS layouts remain outside coordinated local support.

### Coordinated local IIS publication

`app-publisher publish PROFILE TAG ENV --apply --github-token-stdin` requires an interactive terminal and prepared dedicated stopped root sites with exact loopback HTTP or trusted HTTPS bindings. After verified copies the operator fills the destination appsettings outside Publisher and explicitly confirms readiness; Publisher never reads effective values. See [06B](docs/development/increments/06b-owner-configuration-handoff.md). After handoff, recovery is not automatic, even before startup. General subapplications, DNS and shared TLS/SNI bindings are not certified by this adapter. The original LC07 still requires actual Landing health verification in the operator's local laboratory. No connection strings are supplied to Publisher.

### Interrupted operations

`app-publisher publication list` discovers recorded attempts without an ID. `publication status ATTEMPT_ID` reports the recorded source, targets, workspace and transition history, with explicit warnings after configuration handoff or possible startup. Both commands are read-only; an unresolved record blocks new attempts in the local store. No automatic resume, journal deletion, manual recovery certification or assertion that a process is no longer running. See [07B](docs/development/increments/07b-interrupted-attempt-diagnostics.md).

For an application requiring HTTPS in Staging, prepare an existing trusted localhost server certificate in LocalMachine/My (with private key and SAN) under operator authority. The optional laboratory bootstrap flag `--https-certificate-thumbprint=THUMBPRINT` selects local HTTPS instead of HTTP using that public certificate reference. Publisher never creates certificates or modifies certificate trust. Health connects to the exact IPv4 loopback interface with normal TLS validation. See [06C](docs/development/increments/06c-local-https.md).

## Explicit GitHub authentication via Git Credential Manager

Windows operators whose existing `git clone` succeeds using Git Credential Manager can opt into that same cached GitHub login using `--github-gcm`. The switch is accepted by all verified-source commands (`lab bootstrap`, `composition inspect-tag`, `version resolve`, `profile generate`, `configuration generate`, `host check`, `plan`, `prepare`, `stage` and `publish`). It is mutually exclusive with `--github-token-stdin`. The default remains an isolated Git operation with no credential helper.

```powershell
.\app-publisher.exe composition inspect-tag landing-diagnostic v1.0.0.0-preview.1 --github-gcm
.\app-publisher.exe lab bootstrap landing-lab atom-dev-serviu/landing-composition v1.0.0.0-preview.1 C:\inetpub\landing-lab 45100 --github-gcm
```

Only an explicitly selected Git Credential Manager helper is enabled under Git's otherwise isolated configuration; `GCM_INTERACTIVE=Never` prevents sign-in prompts. Credentials must already be cached for the user running Publisher, including when the process is elevated. Publisher never reads or persists the GCM token, and does not fall back to it when `--github-token-stdin` is specified. Git HTTPS URL, recursive gitlink owner, pinned commit, tag and topology checks are unchanged. NuGet feed authentication remains independent (`--nuget-credentials-stdin SOURCE`). Git failure details are classified without ever echoing raw stderr (which can contain secrets).

## Ephemeral target NuGet authentication

`prepare`, `stage` and `publish` accept repeatable `--nuget-credentials-stdin SOURCE` (the exact source name from NuGet.Config). GitHub source PAT, if requested, is read first, then username and password/token for each source in flag order, one line each for redirected input; interactive entries are hidden. Coordinated IIS publish still requires interactive confirmation. Feed names accept ASCII letters, digits, underscore, dot and hyphen (first character letter/digit/underscore); duplicates are rejected case-insensitively. Credentials cannot contain whitespace, control characters or semicolons. The flag uses NuGet's Basic credential environment convention, not a credential provider. Explicit credentials are injected only into the restore child process, with build servers disabled; build/publish run with --no-restore and explicit source variables removed. Existing independently configured credentials for other sources are not changed. No parent environment mutation, credential file, profile or journal serialization. Target restore executes trusted source code and may access credentials; this is not a sandbox, and privileged processes, malicious build code, memory dumps or external tooling can expose them. Never restore untrusted repositories with credentials. Package caches are unaffected. CI uses synthetic values only.

Example: `app-publisher publish landing-lab v1.0.0.0-preview.1 Staging --github-token-stdin --nuget-credentials-stdin serviu_private --apply`.

## Internal CLI conventions (Standalone)

Internal-only commands resolve the GitHub owner without an operator argument. `install landing TAG Staging --root PATH --first-port PORT [--apply]` reads `atom-dev-serviu/landing-composition`; the prefix must be lowercase letters, numbers or hyphens. `init TAG --root PATH --first-port PORT [--apply]` reads `atom-dev-serviu/api-gateway-security`. A fine-grained repository PAT is requested interactively in both preview and apply; apply also prompts for a GitHub username and classic `read:packages` PAT against the configured `GitHub` NuGet source. Never include secrets on the command line or leave credentials installed on the target host.
