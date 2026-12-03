# 01C — Optional local IIS laboratory bootstrap

Requested after the staging checkpoint: generate a Publisher profile and prepare its local IIS resources from the Composition instead of creating them individually in IIS Manager. This is a separate, explicitly invoked **laboratory** capability, not a change to the SERVIU production provisioning boundary. No SQL, app settings, certificates, services, deployed files or application startup.

```powershell
app-publisher lab bootstrap demo example/composition C:\src\composition C:\inetpub\app-publisher-demo 5100
app-publisher lab bootstrap demo example/composition C:\src\composition C:\inetpub\app-publisher-demo 5100 --apply
```

The first command previews the layout from a local checked-out Composition including initialized submodules. It does not claim the checkout is a publishable version or check local IIS availability. The second requires a 64-bit elevated Windows terminal with IIS management components. It checks name, port, path and registration conflicts, creates one empty directory/site/pool per discovered app, binds loopback HTTP only, sets no managed CLR and disables auto-start, grants the pool read/execute access, and registers the Staging profile and bindings. The parent of the new root must exist; the root must not exist. No existing site, pool, profile or binding is adopted or overwritten. No automatic cleanup or rollback after a possible partial change; the operator must inspect conflicts and partial resources before retrying.

## Modeling report

- LaboratoryPort: provisional non-privileged local HTTP range; availability is not semantic construction. LaboratoryProfilePlan derives a complete deterministic layout from the topology, using existing Profile, PlannedApplication and DeploymentBindingSet. Port assignment is lexical by resource name, not startup order; 64-character generated IIS name cap is conservative and rejects rather than truncates. All bindings are Staging. No new environment enum value.
- PlanLaboratoryProfile composes DiscoverComposition; read-only preview requires no mutation algebra. BootstrapLaboratoryProfile rejects existing registration/bindings, invokes a new-resource-only provisioning capability, then composes CreateProfile and BindApplication. No claim of transaction across IIS, ACLs and the registry. A failed registration after IIS creation can leave an incomplete laboratory. No automatic resume/adoption.
- Grounding uses the locally installed Microsoft.Web.Administration through an embedded fixed Windows PowerShell script; input is JSON on stdin, no command interpolation. Loopback HTTP, dedicated ApplicationPoolIdentity, no CLR, disabled auto-start, read/execute ACL. Checks against existing IIS paths, bindings and active TCP listeners are snapshots; no guarantee against concurrent external changes, excluded port ranges, short-path aliases in existing IIS configuration, site-level authentication policy or future port use. No installation of IIS features from the application.
- Hosting exposes explicit `--apply`; preview is read-only, not approval. The local checkout supplies inventory only, not publish authorization; tagged inspection and participant tags still required for a later publication. HTTPS/SSO and SQL configuration remain external.
- Modeling Laws and semantic/effect tests added. Real IIS verification is separate from generic Windows/Linux compilation and tests; CI result pending.

References: Microsoft [SiteCollection.Add](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.administration.sitecollection.add?view=iis-dotnet), [Application Pool Identities](https://learn.microsoft.com/en-us/iis/manage/configuring-security/application-pool-identities). No verified conceptual contradiction; this is an optional extension to the local laboratory, preserving the original deployment boundary.
