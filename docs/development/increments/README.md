# Checkpoint — Cut 01 implementation

This is an implementation checkpoint, not a revision of the historical approved scope or a certificate of publication.

## Increment evidence

| Increment | Implemented behavior | Verified run (Windows and Linux) |
|---|---|---|
| 00 | Public build/test/publish | [47031652807](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47031652807) |
| [01](01-profile-registration.md) | Profile register/read/list | [47033441348](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47033441348) |
| [01B](01b-environment-bindings.md) | Per-environment binding | [47033958903](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47033958903) |
| [02A](02a-tag-resolution.md) | Tag resolution | [47033843434](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47033843434) |
| [02B / 03B](02b-verified-source-inspection.md) | Isolated verified tagged checkout, participant tags, recursive pins | [47034609854](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47034609854) |
| [03A](03a-static-composition-discovery.md) | Static AppHost inspection and topology | [47034362326](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47034362326) |
| [04A](04a-read-only-installation-candidate.md) | Candidate plan, semantic validation and AppCmd adapter | [47034909834](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47034909834); actual IIS observation unverified |
| [05A](05a-artifact-preparation.md) | All artifacts or failed preparation, SHA-256 evidence | [47035205226](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47035205226) |
| 05A integration | Real Git + .NET projects, success and failing second build | [47035429091](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47035429091) |
| [05B](05b-stage-revalidation.md) | Candidate/preparation consistency and re-observation | [47035613051](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47035613051) (check run for final result) |
| [01C](01c-local-laboratory-bootstrap.md) | Optional creation of new local IIS resources and Staging bindings from an observed Composition | [Verified source bootstrap and synthetic real IIS fixture](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47037635884); no real Landing deployment |
| [01D](01d-authorized-environment-profiles.md) | Nonempty explicit environment selection, per-environment files and authorized physical targets | [Verification](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47040640864); see run result |
| [01E](01e-profile-generation.md) | Generalized per-environment defaults/overrides and atomic create-only profile generation | [Verified Windows/Linux and IIS fixture](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47061397816) |
| [04B](04b-host-and-sql-prerequisites.md) | Read-only host observation; SQL observation withdrawn by operator | [Historical host/SQL verification](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47062252676); current SQL responsibility external |
| [04C](04c-operational-configuration.md) | Version-bound null-only appsettings templates; owner-managed runtime configuration supersedes IIS-variable observer | [Verified](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47079307051) |
| [04D](04d-iis-status-absolution.md) | SQL inspection withdrawn; explicit manual IIS status mode and journaled file-only publication | [Verified Windows/Linux and real IIS/manual file fixtures](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47079307051) |
| [04E](04e-artifact-runtime-compatibility.md) | Integrated staged host/runtime compatibility and destination access checks | [Verified](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47083327295) |
| [07A](07a-publication-journal.md) | Persistent attempt manifest, append-only semantic transitions and first-cut admission | [Verified Windows/Linux, real IIS and SQL](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47062587603) |
| [06A](06a-installation-execution.md) | Journaled execution, exact copy/verification, bounded pre-start recovery, isolated loopback startup and real HTTP checks | [Verified real disposable IIS installation, recovery and health](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47068179023); production Hosting not connected |
| [06B](06b-owner-configuration-handoff.md) | Coordinated local IIS CLI with explicit owner-managed appsettings handoff | [Verified real IIS](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47083771321) |
| [07B](07b-interrupted-attempt-diagnostics.md) | Read-only listing and diagnosis of unresolved attempts; no automatic crash recovery | [Verified](https://github.com/atom-dev-serviu/app-publisher/actions/runs/47084025611) |
| [06C](06c-local-https.md) | Local HTTPS using an existing trusted certificate, including laboratory bootstrap | CI pending |
| 08 | Actual Landing local laboratory | Source candidate and operator guide prepared; actual tags and local installation pending |
| 08A | Windows CI laboratory package with revision/file inventory | CI pending |

The reports in each increment were recorded at the time of implementation; this index points to subsequent verification. No test result is inferred merely from the presence of a test.

## Observed development issues and corrective actions

- Windows Git fixtures contained read-only object files: cleanup was adapted and reverified in run 47033843434.
- LanguageExt v5 sequence construction/collection overloads were adapted to the installed contracts; subsequent static discovery passed.
- The real two-application fixture deliberately fails the second application's compilation. The first artifact exists but the second is not published, and Work rejects the complete preparation. The successful scenario produces both real .NET Hosting artifacts, checks their Staging web.config and cleans the owned fixture workspace. No IIS destination exists in this fixture.
- The .NET build and tests were executed through GitHub Actions, not through an assumed local SDK.

## Decisions still provisional

The stable tag syntax and precedence, explicit versioned participant-tag map, same-owner source restriction, non-overwriting profile storage, PAT via stdin, dedicated empty IIS destinations and external application configuration are realizations or conservative candidate restrictions, not new globally ratified scope requirements. Historical tag consistency is now checked within the local journal on admission; real IIS diagnostics and their execution-time integration, protected profile administration, application configuration, cancellation and recovery remain work.

Current execution boundary: manual file publication and coordinated local loopback HTTP CLI with owner configuration handoff verified; local HTTPS support implemented with new CI pending. General IIS layouts, exact current-runtime observations and actual Landing validation are not inferred from the synthetic fixture. Actual Landing requires a verified target tag and participant manifest, laboratory bindings and external configuration from its responsible owner.

## Contextual version convention — correction to 02A

See [10 — four-part contextual publication tags](10-contextual-publication-tags.md). The stable-only candidate policy is superseded; legacy stable tags remain readable. CI pending.
| [08 — Landing → Account Management](08-account-management-differential-case.md) | Identidad operacional, decisión diferencial y pruebas de conservación de cuatro participantes compartidos | Modelo y regresiones sintéticas; no es instalación real |
| [08C — preparación selectiva](08c-selective-differential-preparation.md) | Scope parcial, Feature de preparación + reobservación y `prepare-diff` | Source/build desde repositorios Git locales de fixture; sin despliegue en IIS/SQL. Ver CI PR #2 |
| [08D — admisión y protocolo diferencial](08d-differential-execution-journal.md) | Manifiesto y evolución diferencial independientes, journal persistente + CAS y orquestación de Work sin adaptador IIS | Laboratorios de journal y efectos simulados; sin despliegues reales. Ver CI PR #2 |
| [08E — reconciliación con Standalone](08e-standalone-differential-reconciliation.md) | Puertos conservados, verificación de journal previo y CLI `install` selectivo sin perfiles | E2E Windows/IIS sintético 1+1 + modelo sintético 4+1; sin instalación en SERVIU |
| [08B — observación instalada](08b-read-only-installed-observation.md) | Inspección de archivos reales, presencia de configuración, salud HTTP y Feature `PlanDifferentialPublication` + CLI `plan-diff` | Solo lectura; sin preparación, ejecución ni journal diferencial. Consultar CI del PR #2 |
