# 01D — Explicit environment configuration and authorized destinations

## Accepted scope clarification

A04/V09/D05/D09/I01 and the operator's subsequent clarification: a profile has **at least one**, not necessarily every, recognized environment. Staging and Production may be on separate servers, with different IIS applications, directories, pools and public URLs. The absence of the other environment is valid. A requested environment must exist in that profile; no fallback, implicit creation or default. The profile owns the expected operational destinations; IIS observation is evidence to validate against them, not authority to invent new destinations.

## Spaces modeling report

- DeploymentEnvironment remains the existing MaintainedSpace of Staging and Production.
- Profile has an immutable nonempty distinct selection of environments. Value equality includes the selection canonically sorted (not input order). EnvironmentConfiguration owns the per-environment set of bindings, including scope, resource uniqueness, IIS identity/URL conflicts and physical destination overlap. Empty/partial bindings are explicitly allowed during configuration assembly, but do not satisfy DeploymentBindingSet's complete topology coverage. No claim of publication readiness from profile creation.
- DeploymentBinding now includes the authorized physical path and pool. PlannedApplication cannot accept a different destination or pool. InitialInstallationCandidate checks observed path/pool case-insensitively, in addition to prior IIS identity, link, empty-directory, pool-dedication and collision evidence. This is a conservative comparison of canonical paths, not identity proof against hostile local administrators.
- No Evolvable added: the current operation creates a registration and adds bindings; replacement/deletion and environment evolution remain unspecified.
- Incoherence corrected: the former realization allowed a registration with zero environments and inferred physical destination/pool entirely from IIS. Neither was adequate to the agreed authority.

## Work and Grounding modeling report

CreateProfile persists the selected environments together with a manifest in a newly created profile directory. BindApplication and ListBindings validate environment membership before their capabilities execute. PlanInitialInstallation reads bindings before accessing the remote source; PrepareComposition rejects an absent environment before tag resolution or workspace acquisition; stage composes the planning and preparation operations. Lab bootstrap generates a Staging-only profile from verified remote sources and includes the physical targets/pools in its bindings. No source credentials in the profile.

Profile persistence: `profile-NAME/profile.json` with `staging.json` and/or `production.json` as selected. Files contain materialized explicit bindings, not a second Composition inventory. The initial directory is published using a same-volume move; binding additions serialize cooperating writers with an exclusive lock and replace the file after writing a temporary file. This does not establish crash durability or protection against external edits. A corrupt/missing declared environment file or an old flat profile is rejected. No automatic migration is performed because there is no authorized path/pool evidence in the old records. Existing records are not destroyed.

## Evidence and risks

New tests cover single/both environments, empty and duplicate rejection, no fallback (including plan/prepare before remote access), per-environment file isolation, persisted paths/pools, overlapping paths, legacy/incomplete storage rejection, and observed IIS drift. Existing real Git/.NET and disposable Windows IIS tests are adapted. See the checkpoint index for CI results. The actual client's IIS, DNS, TLS and SQL have not been modified.

Pending: generic defaults/overrides generator, explicit environment/binding update operations, protected profile administration and later execution-time revalidation/authorization, durable recovery. A profile may declare a single environment without being fully mapped yet. This implementation uses explicit physical paths per application; no common root is mandatory. No changes to the scope of publication itself.
