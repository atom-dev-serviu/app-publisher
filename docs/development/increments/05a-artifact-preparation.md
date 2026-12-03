# Increment 05A — Complete artifact preparation

Standalone `prepare PROFILE TAG ENV [--github-token-stdin]` acquires a verified isolated source workspace and prepares every application in Release. No IIS or SQL operation. Prepared artifacts are retained in the owned diagnostic workspace; a future full publication will own cleanup after success.

## Modeling report

- PreparationWorkspaceId: Guid provisional artificial identity; no domain format prescribed. Grounding keeps a process-local ownership registry; a semantic identifier is not permission to write arbitrary paths.
- PreparationWorkspace: accepted source evidence from the acquired workspace, not a path alone. PreparedApplication requires matching application, environment, workspace path and accepted artifact manifest. ArtifactFile represents content SHA-256, observed length and safe relative path; ArtifactManifest requires nonempty root web.config and matching Hosting DLL/deps/runtimeconfig, rejects Windows collisions. PreparedComposition accepts only the entire expected set, same workspace/environment.
- PrepareApplication owns restore -> build -> publish; its algebra requires only these three effects. PrepareComposition composes ResolvePublicationTag, owned workspace acquisition and every required PrepareApplication; failure short-circuits and cannot produce a complete successful response. No target-deployment capacity exists in either algebra.
- Grounding runs actual .NET CLI with the arguments used by the validated legacy sequence. It checks the published web.config environment and hashes all files without following links. NuGet access for target applications is separate and can use externally supplied environment credentials; Publisher itself remains public-only. Raw build output is intentionally not printed or persisted because arbitrary build code can emit secrets. Diagnostics currently provide stage/resource/exit/workspace, not detailed compiler output.
- Workspace acquisition cleans incomplete checkouts; later preparation failures can retain diagnostic workspaces. No guarantee of safe deployment, cooperative cancellation, durable execution ledger or cleanup after actual publication. Real target build code is trusted code, not sandboxed by this tool.
- Tests: pure artifact integrity/shape and deferred complete/failing preparation with fake capabilities. Real .NET artifact fixture is the next verification activity; no claim of real build or IIS validation until it executes.

No verified conceptual contradiction identified. Incomplete artifact size, target permissions, runtime and SQL checks remain outside the standalone prepare operation.
