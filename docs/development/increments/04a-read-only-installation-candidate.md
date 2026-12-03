# Increment 04A — Read-only initial installation candidate

A05, D05, D09, P05, I01, I08, I09, O01; partial planning only. The CLI `plan PROFILE TAG ENV [--github-token-stdin]` composes tagged source inspection, environment binding lookup, IIS observation and pure candidate acceptance.

## Modeling report

- DeploymentBindingSet validates exact complete coverage of the discovered topology, profile/environment, distinct IIS app and address identities. No duplicate membership inventory. Extra bindings are rejected in this cut.
- WindowsInstallDirectory models observed canonical local non-root path; conservative case-insensitive containment. IisApplicationPoolReference is an external identity. PlannedApplication binds the app to its destination and derives health URL relative to the configured application base.
- InitialInstallationCandidate requires every target observed, existing empty unlinked directory, positive observed free space, dedicated pool, distinct nonoverlapping targets, no other IIS vdir contained in the destination, and SDK presence. It follows the accepted startup order. Dedicated pools and empty destinations (configuration supplied outside target directories) are conservative first-cut realization choices, not newly approved general policy. Parent site physical directories are allowed; a target must not contain a foreign virtual directory.
- PlanInitialInstallation owns coordination; the module algebra composes child Features and read-only environment observation. No operation modifies IIS or files in the target. AppCmd uses the specific property queries described in [Microsoft documentation](https://learn.microsoft.com/en-us/iis/get-started/getting-started-with-iis/getting-started-with-appcmdexe); no broad configuration or secrets dump.
- Pending: SQL empty-state evidence, external configuration, hosting runtime, permissions, artifact size/disk precheck, persisted state/history, revalidation immediately before deployment, and actual Windows/IIS laboratory execution. This is explicitly a candidate, not an executable authorization.
- Tests cover exact mapping, deterministic startup order and relative health URI, absent/occupied/linked/overlapping/shared/foreign targets with synthetic evidence. Actual AppCmd interaction has not been exercised in the user's environment. CI for this revision pending.

No verified conceptual contradiction identified. No claim of full increment 04 or actual deployment readiness.
