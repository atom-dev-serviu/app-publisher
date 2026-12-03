# App Publisher

Public application publication tool, developed in C# using VSlices. The first use case is the coordinated initial installation of a Composition on prepared Windows/IIS infrastructure. This checkpoint implements reproducible build, profile registration, version/source inspection, read-only installation planning and complete artifact preparation. **No application deployment, IIS start/stop or SQL modification command is exposed.** Optional local laboratory bootstrap can create new empty IIS resources.

## Build and execute

```sh
dotnet restore Publisher.sln --configfile NuGet.Config
dotnet build Publisher.sln -c Release --no-restore
dotnet run --project tests/Publisher.RegressionTests -c Release --no-build
dotnet publish src/Publisher.Hosting -c Release --no-build -o artifacts/publisher
dotnet artifacts/publisher/app-publisher.dll --help
```

Requires .NET 10 SDK and Git for source operations. All Publisher build dependencies resolve from NuGet.org; no organizational feed or credentials are required. Target builds may require separately provisioned NuGet access. The CI uses synthetic repositories and applications, never private sources or target credentials.

## Current CLI

Use `dotnet artifacts/publisher/app-publisher.dll` in place of `app-publisher` if no executable alias is configured.

| Command | Current behavior |
|---|---|
| `scope` | Reports the first-cut boundary. |
| `profile create NAME OWNER/REPO` | Registers a repository profile locally. |
| `profile get NAME` / `profile list` | Reads registered profiles. |
| `profile bind NAME ENV RESOURCE SITE VIRTUAL_PATH BASE_ADDRESS` | Associates a discovered resource with an existing IIS application, per environment. |
| `profile bindings NAME ENV` | Reads configured associations. |
| `version resolve PROFILE TAG` | Resolves the selected latest eligible Composition tag. |
| `composition inspect DIRECTORY` | Inspects supported AppHost declarations from a local directory; no revision verification. |
| `composition inspect-tag PROFILE TAG` | Verifies the tagged source, participant tags, recursive gitlinks and topology. |
| `plan PROFILE TAG ENV` | Inspects prepared local IIS resources without modifying them; returns a candidate, not authorization. |
| `prepare PROFILE TAG ENV` | Obtains a fresh verified source, restores, builds and publishes all applications to a temporary workspace, with artifact digests. |
| `stage PROFILE TAG ENV` | Combines planning and preparation, re-observes the targets and rechecks artifact hashes and observed aggregate file-byte capacity. No deployment. |
| `lab bootstrap NAME OWNER/REPO TAG NEW_ROOT FIRST_PORT [--github-token-stdin] [--apply]` | Fetches and verifies the tagged Composition in a fresh private workspace; previews a new local Staging profile and its empty IIS sites/pools. Explicit `--apply` creates them and registers bindings; no app deployment. |

ENV is explicitly `Staging` or `Production`. `plan` and `stage` need local Windows/IIS; other commands are cross-platform. GitHub source commands accept an optional `--github-token-stdin` for a short-lived fine-grained read token supplied by the operator. Never put a token in CLI arguments, a profile or source control. The token is not minted or automatically revoked by Publisher. With this flag, an interactive terminal reads the token without echo; redirected input is read from stdin. Do not put a literal token in shell history. Profile storage defaults to the current user's LocalApplicationData/AppPublisher/profiles. Profile/binding creation is non-overwriting at this checkpoint.

### Prepare a local IIS laboratory

No manual source checkout or configured GitHub login is required. See [local laboratory bootstrap](docs/development/increments/01c-local-laboratory-bootstrap.md) for preview/apply usage and prerequisites. This is optional and restricted to new local Staging resources, not provisioning in SERVIU.

### Source convention (provisional)

The Composition tag must be the latest eligible stable numeric tag (`vMAJOR.MINOR[.PATCH]`); an ambiguous or older selection fails. A participant may intentionally be on an earlier tag than its own latest. The explicit application-owning participant tag map is read from a versioned `publication-tags.json` at the Composition root:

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

## Scope and evidence

- [Scope elicitation](docs/behavior-matrix-review.md)
- [Technology decision](docs/decisions/001-powershell-to-vslices-csharp.md)
- [First cut](docs/scope/cut-01-landing-initial-installation.md)
- [History](docs/history/README.md)
- [Increment checkpoint and verified CI](docs/development/increments/README.md)
- [Architecture](docs/architecture/README.md)

The CLI is a Hosting realization, not a separate domain or project. Spaces, Work, Grounding and Hosting preserve the template's dependency direction. Desktop UI is a possible future realization. No private Authentication packages, SQL fixtures from private repositories or service deployment workflows are required.

## Remaining first-cut work

Actual installation against prepared IIS, prerequisite evidence (SQL initial state, external configuration/SSO, hosting runtime, permissions and operational capacity), durable execution journal, bounded recovery/cancellation, health verification of the real Landing composition and installed-state evidence. The laboratory is local to the operator; CI results do not establish that it is configured, that migrations are reversible or that Landing is operational.
