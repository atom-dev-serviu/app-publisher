# Increment 03A — Local static Composition discovery

D03/D04/D06/D07/D10 and I09 (partial). Inspect a local source tree, not a verified tag or published artifact. No AppHost execution, MSBuild evaluation, Docker or network access. Requires exactly one supported Aspire AppHost project and direct top-level AddProject<T>(literal) declarations with one health route; declared ProjectReferences must match. WaitFor relations preserve application startup dependencies and separately record known external SQL infrastructure. Only the supported fluent grammar is accepted; no universal evaluator of C# or MSBuild is claimed.

## Modeling report
- LocalSourceDirectory: an external path reference, not proof of a verified source checkout.
- CompositionProjectReference, HealthCheckPath, ExternalResourceReference: nominal references/route; confinement and existence are additionally checked with effects. Unsupported aliases, conditional project refs, linked paths and dynamic registrations are rejected.
- CompositionApplication: typed project/resource/health and startup waits, canonical ordering. External waits are not deployed.
- CompositionTopology: nonempty, unique resource/project, all application dependencies resolved, no cycle. Deterministic topological order. Record/Seq equality is explicitly tested across independently constructed equivalent observations.
- DiscoverComposition owns the operation and minimal Inspect capability; Grounding observes syntax using Roslyn and XML, Work applies pure semantic acceptance. No execution of AppHost, including test-only guards/credentials.
- Provisional: supported static convention, aliases derived from project file names, only SQL infrastructure understood, fixed direct fluent methods, one health path; not a proof of arbitrary C# topology. WithReference does not imply WaitFor.
- Limits: does not verify gitlinks, participant tags, exact checkout, project executability, actual IIS topology, or configuration. The local inspection command cannot authorize publication. Independent application errors are collected, individual application transforms currently short-circuit.
- Tests: deterministic order/equality, graph negatives, static 4-app fixture, ambiguous AppHost, dynamic registration. CI pending for this commit.

No verified conceptual contradiction identified. Revisit discovery contract when a real supported Composition cannot be faithfully observed.
