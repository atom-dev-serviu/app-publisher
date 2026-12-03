# Native AOT distribution candidate

Technical increment between Cut 01 and Cut 02. No change to publication semantics or production authority.

Pattern from vslices/tooling at d2682c7a7d3a454923cfe01ba1f7ef0bf437c654: managed verification, RID-specific Native AOT publish, direct executable smoke and downloadable ZIP with SHA-256. Publisher initially targets win-x64 and linux-x64; coordinated IIS remains Windows-only. No installer, release tag or self-updater added. Native publish is explicit via `dotnet publish src/Publisher.Hosting -c Release -r win-x64 -p:PublishAot=true` (or linux-x64). Existing managed artifact remains available independently.

Storage and stdin JSON use generated metadata, preserving existing names, nulls, strictness, indentation and schemas. The executable disables default reflection-based JSON. No AOT warnings are suppressed. Roslyn syntax inspection stays in process provisionally; the CI smoke exercises the actual native parser. If the linker or runtime exposes incompatibility, review it before choosing a managed companion as in VSlices CLI.

Native smoke verifies help, scope, profile write/read across processes, journal listing and static AppHost discovery. Full native IIS installation and nonempty journal roundtrip have not yet been demonstrated: existing IIS regression tests still execute managed code. Do not treat native package existence as certification of LC07 or all native behavior. CI pending.

First CI (47099243621): managed build passed on both platforms, but Linux regressions failed 17/122 due to SYSLIB1031 (duplicate generated name StoredBinding). Distinct environment/publication DTO names resolve the metadata collision without changing JSON fields. Treat missing or ambiguous generated metadata as build errors. Native compilation was skipped by the failed prerequisite; new verification pending.

Second CI (47100230172): managed regressions and synthetic IIS HTTP/HTTPS passed. Native compilation failed on both RIDs with an internal ILC 10.0.15 IndexOutOfRangeException. Operator decision: native distribution is Windows x64 only; remove Linux native job/artifact, retain conventional cross-platform regression coverage. Windows ILC diagnosis remains pending. This supersedes the initial two-RID distribution proposal.
