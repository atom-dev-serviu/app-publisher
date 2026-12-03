# Increment 01B — Operational environment bindings

Scope V09, D05, LC01/LC03. A registered profile can associate an AppHost resource with an existing IIS site/virtual application path and HTTP(S) base address, separately for Staging and Production. AppHost remains authority over membership. A binding does not assert that a resource exists in the Composition or in IIS; that contextual validation belongs to planning.

## Modeling report

- DeploymentEnvironment: the two agreed ASP.NET Core environment values form a MaintainedSpace; no Laboratory value, no default.
- ApplicationResourceReference: external AppHost identity; provisional supported lower-case naming convention used as storage key. Unsupported names fail closed.
- IisApplicationReference: external identity (site and virtual application path); physical path and pool are acquired later from IIS. No creation of IIS resources. Exact value equality is not proof of distinct IIS resources: planning must canonicalize physical paths and account for case-insensitive IIS identity.
- ApplicationBaseAddress: HTTP(S), no embedded credentials/query/fragment; trailing slash denotes application root. No network validation in Transform.
- DeploymentBinding: pure value equality; registry uniqueness is profile/environment/resource, not full equality. A repeated binding is rejected; replacement and removal remain undefined, rather than silently overwriting.
- Features BindApplication and ListBindings require existing profile first, expose only required capabilities and use Eff failure for duplicate registration. No invocation of IIS. File adapter scopes records per environment and performs non-overwriting writes.
- No verified contradiction; open questions: exact AppHost naming contract, binding replacement, authorized target paths, health endpoint semantics. Verification: construction, exact maintained selection, duplicate rejection, environment isolation and local storage tests included. CI for this revision pending.

CLI: `app-publisher profile bind NAME ENV RESOURCE SITE VIRTUAL_PATH BASE_ADDRESS` and `app-publisher profile bindings NAME ENV`. Configuration remains credential-free. Destination completeness cannot be certified before the Composition is discovered. No claim of full profile validation.
