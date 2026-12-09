# Command outcomes, diagnostics and admission — evolving plan

Date: 2026-12-08. Status: draft for discussion; not an implementation authorization.
Baseline reviewed: [0081cf7](https://github.com/atom-dev-serviu/app-publisher/tree/0081cf7bb2cb472aef6ef19c668ab8ba21932788), executable tested in SERVIU. Branch base: e15564b306eba847829f6c13d510a200815f3f04, direct descendant with safe standalone failure details and preparation-only admission changes. Ubuntu checks passed; standalone checks failed at this base. Reconcile that regression and review the delta before implementation. Preserve the previous branch and the tested executable. Existing [behavior matrix](../behavior-matrix-review.md) remains authoritative for its accepted behaviors. This plan proposes response semantics, not new authorization for operational effects.

## Motivation and evidence

Endorsment failed with CS1061 because eight tracked files were absent from the checkout despite the correct SHA; all had absolute paths longer than 260 characters. Manual SUBST and restoration enabled compilation. Automatic virtual workspaces were subsequently implemented. A historical failed attempt blocked a fresh Landing installation until attempts were removed. The operator reports successful installation in SERVIU, with appsettings/database selection still pending. Database selection is outside this plan.

Static review of Hosting, Work, Spaces and Grounding at 0081cf7 identified generic exit 2, discarded errors (Fail: _), generic exception catches, code-only build diagnostics, silently failed diagnostic writes, global historical admission blocking, no-change treated as failure, journal Succeeded preceding ledger persistence, and ephemeral paths exposed as durable evidence. e15564b partially addresses some of these; do not assume either complete resolution or identical behavior without reviewing it.

## Proposed common contract

Outcome: Succeeded | NoChangesRequired | PartiallyCompleted | Rejected | Failed | Cancelled | Uncertain.
InProgress is nonterminal.
Operational state: Unchanged | TargetVerified | AwaitingConfiguration | PartiallyModified | PreviousStateRestored | Inconsistent | Unknown.
Keep outcome, observed state, scope of effects, phase and evidence independent. Unchanged means no effects attributable to this attempt within the stated scope, not an assertion that the external world never changed. Queries can succeed when the queried attempt failed. Preview may successfully discover an inadmissible plan.

Response fields: command, execution/attempt identity, outcome, stable reason code, phase, affected participant/resource, expected and observed evidence, sanitized tool detail, effects confirmed/possible/unknown, recovery condition, physical diagnostic/workspace locations if actually available, warnings. Never claim an unavailable diagnostic exists. Do not treat a cleanup warning as failure of an already verified target. Preserve Eff failure channel; Grounding observes, Spaces models, Work interprets, Hosting renders without dropping meaning.

Proposed exits: 0 success/no changes; 1 unexpected unclassified; 2 invalid command/arguments/authorization; 3 rejected by observed state; 4 failure without operational effects; 5 failure with known operational effects; 6 cancelled; 7 uncertain; 8 target reached but mandatory record incomplete. Define precedence and compatibility before implementation.

## Transversal matrix

IDs are proposals, not implemented codes. For failures preceding provisioning, report absence of Publisher deployment effects only when supported; otherwise qualify uncertainty.

| ID | Condition | Required response |
|---|---|---|
| ARG01 | Unknown command | Name and valid alternatives |
| ARG02 | Missing required argument | Exact missing argument |
| ARG03 | Invalid argument | Value (if safe), constraint and syntax |
| ARG04 | Conflicting/duplicate options | Name conflicting options |
| ARG05 | Missing apply authorization | Explain authorization |
| AUTH01 | Missing credential | Required credential type |
| AUTH02 | Rejected credential | Provider and operation |
| AUTH03 | Insufficient permissions | Inaccessible resource |
| AUTH04 | Verified expiry | Renewal |
| AUTH05 | Operator cancels credentials | Cancelled; scoped effects |
| AUTH06 | Missing Git Credential Manager | Installation/check guidance |
| AUTH07 | NuGet alias preparation failure | Feed alias |
| SRC01 | Git absent | Dependency and check |
| SRC02 | Repository inaccessible | Repository and evidenced cause; distinguish absence/access |
| SRC03 | Missing tag | Requested tag and eligible alternatives |
| SRC04 | Stale tag | Requested/latest eligible |
| SRC05 | Ambiguous latest | Candidate tags |
| SRC06 | Tag changed | Expected/observed SHA; invalidate |
| SRC07 | Pinned commit inaccessible | Repo, gitlink, SHA |
| SRC08 | Unauthorized source | Violated source boundary |
| SRC09 | Invalid gitmodules | Declaration and gitlink |
| SRC10 | Incorrect checkout SHA | Expected/observed |
| SRC11 | Incomplete checkout | Missing tracked paths |
| SRC12 | Modified checkout | Unexpected tracked paths |
| SRC13 | Nesting/count limit | Limit and dependency |
| SRC14 | Git timeout | Operation, repo, duration |
| SRC15 | Network/TLS/redirect failure | Evidence-based category |
| SRC16 | Invalid/missing tag manifest | File and declaration |
| SRC17 | Participant tag/commit mismatch | Participant, tag, SHAs |
| WKS01 | Workspace creation failure | Base path and cause |
| WKS02 | Privacy permissions unverified | Stop, explain |
| WKS03 | No free drive letter | Available/occupied evidence |
| WKS04 | SUBST unavailable/fails | Operation and exit |
| WKS05 | Mapping lost | Expected mapping; stop |
| WKS06 | Mapping points elsewhere | No writes/deletion |
| WKS07 | Path materialization failure | Missing path and length if verified |
| WKS08 | Release failure | Letter and safe release guidance |
| WKS09 | Workspace deletion failure | Physical retained path and cause |
| WKS10 | Abandoned workspace | Identify; verify ownership/use before deletion |
| CMP01 | No AppHost | Invalid composition |
| CMP02 | Multiple AppHosts | Candidates |
| CMP03 | AppHost syntax error | File/location |
| CMP04 | Unsupported Aspire syntax | Unsupported construct |
| CMP05 | Invalid ProjectReference | Source and reference |
| CMP06 | Missing Hosting | Expected path |
| CMP07 | Duplicate alias/resource | Conflicting declarations |
| CMP08 | Unknown dependency | Application and dependency |
| CMP09 | Cycle | Cycle path |
| CMP10 | Invalid/missing health check | Application and requirement |
| CMP11 | No publishable app | Explanation |
| CMP12 | Ambiguous ownership | App and candidates |
| BLD01 | SDK absent/incompatible | Required/observed SDK |
| BLD02 | Restore feed inaccessible | Feed and participant |
| BLD03 | Missing package | Package/version |
| BLD04 | Dependency conflict | Conflicting dependencies |
| BLD05 | Restore auth rejected | Feed, no secrets |
| BLD06 | C# error | Code, file, line, safe message |
| BLD07 | MSBuild error | Target, project, safe diagnostic |
| BLD08 | npm error | Stage and safe diagnostic |
| BLD09 | TypeScript/frontend error | File, code, safe diagnostic |
| BLD10 | Publish failure | Project and cause |
| BLD11 | Timeout | Tool, operation, duration |
| BLD12 | Process launch failure | Executable and cause |
| BLD13 | Incomplete artifact | Missing required files |
| BLD14 | Artifact changed | File and expected/observed evidence |
| BLD15 | Unauthorized links | Rejected path |
| BLD16 | Runtime incompatible | Required/available framework |
| BLD17 | Insufficient space | Required/available if known |
| BLD18 | Unclassified tool failure | Safe evidence; cause unknown |

F01: no deployment if preparation of a required application fails.

## Standalone install preview

| ID | Observation | Decision/response |
|---|---|---|
| INS01 | Dedicated site/pool/path/port available | Install |
| INS02 | Existing matching verified provenance | Conserve; state guarantees checked/pending |
| INS03 | All satisfied | NoChangesRequired after required checks |
| INS04 | Mixed new and conserved | Show both sets |
| INS05 | Site without directory | Block: inconsistent |
| INS06 | Directory without site | Block: unattributed directory |
| INS07 | Pool name occupied | Block: identify pool |
| INS08 | Port occupied | Block: port/conflict |
| INS09 | Physical path differs | Block: expected/observed |
| INS10 | Shared/wrong pool | Block: affected apps |
| INS11 | Binding mismatch | Block: scheme, port, certificate |
| INS12 | Site/pool stopped | Block: observed state |
| INS13 | AutoStart incorrect | Block: setting |
| INS14 | Foreign IIS apps | Block: identify conflict |
| INS15 | Invalid/missing installed manifest | Block: provenance |
| INS16 | Invalid/missing origin journal | Block: provenance |
| INS17 | Installed revision differs | Block: update not supported in Standalone |
| INS18 | Incomplete observation | Reject; missing evidence |
| INS19 | Prior attempt affects targets | Explain conflicting effects and recovery |
| INS20 | Prior attempt independent | Informational, not a block solely by history |

## Standalone install --apply

| ID | Circumstance | Outcome | Operational state/response |
|---|---|---|---|
| APP01 | Target satisfied | NoChangesRequired | TargetVerified |
| APP02 | Plan blocked | Rejected | Unchanged |
| APP03 | Active lock | Rejected | No effects by this attempt |
| APP04 | Legitimate historical conflict | Rejected | Identify scope |
| APP05 | Journal open failure | Failed | Unchanged |
| APP06 | State changed since preview | Rejected | Reobserve |
| APP07 | Checkout failure | Failed | Unchanged |
| APP08 | Restore failure | Failed | Unchanged |
| APP09 | Build failure | Failed | Unchanged |
| APP10 | Artifact publish failure | Failed | Unchanged |
| APP11 | Artifact/precondition invalid | Rejected | Unchanged |
| APP12 | Provisioning failure | Failed/Uncertain | Partial/unknown; enumerate effects |
| APP13 | Provisioning mismatch | Failed | Inconsistent |
| APP14 | Copy failure | Failed | PartiallyModified |
| APP15 | Copied hash mismatch | Failed | Inconsistent |
| APP16 | Waiting for configuration | InProgress | AwaitingConfiguration |
| APP17 | Operator declines | Cancelled | AwaitingConfiguration |
| APP18 | Configuration/artifact invalid | Failed | PartiallyModified |
| APP19 | IIS start fails | Failed | PartiallyModified |
| APP20 | Start timeout | Uncertain | Unknown |
| APP21 | Health incorrect response | Failed | PartiallyModified |
| APP22 | Health no response | Failed | Availability unverified |
| APP23 | AutoStart unverified | Failed | Partial verification |
| APP24 | Conserved participant changed | Failed | Inconsistent |
| APP25 | Manifest write fails | PartiallyCompleted | Provenance incomplete |
| APP26 | Journal event write fails | Uncertain | Last confirmed phase/effects |
| APP27 | Ledger write fails | PartiallyCompleted | Reconcile record, not reinstall |
| APP28 | Cleanup fails | Warning | Preserve verified outcome if applicable |
| APP29 | Interrupted before provisioning | Cancelled/Failed | Unchanged if evidenced |
| APP30 | Interrupted during provisioning | Uncertain | Unknown |
| APP31 | All required effects and records verified | Succeeded | TargetVerified |

After provisioning, recovery must identify affected resources and evidence; no automatic general rollback or SQL reversal.

## Standalone install --reconcile-attempt

| ID | Condition | Response |
|---|---|---|
| REC01 | Invalid GUID | Invalid identifier |
| REC02 | Missing attempt | ID and root |
| REC03 | Already closed | Existing outcome, no duplicate closure |
| REC04 | Wrong composition | Requested/recorded |
| REC05 | Root/environment mismatch | Differences |
| REC06 | Tag/SHA mismatch | Differences |
| REC07 | Recognized pre-provisioning history | Candidate for verified closure |
| REC08 | Unexpected existing resources | Identify contradictions |
| REC09 | Conserved health/provenance fails | Participant and guarantee |
| REC10 | Provisioning started | Automatic reconciliation unsupported |
| REC11 | Invalid/unknown history | Preserve evidence; intervention |
| REC12 | Closure write failure | Record outcome uncertain |
| REC13 | Verified closure | ClosedWithoutInstallation; reevaluate |

## Standalone init (single service)

| ID | Condition | Response |
|---|---|---|
| INI01 | Valid tag and free destination | Preview |
| INI02 | No free port | Examined range |
| INI03 | Destination occupied | Conflicting resource |
| INI04 | Already installed | State/provenance; no overwrite |
| INI05 | Not exactly one Web SDK project | Candidates |
| INI06 | Checkout mismatch | SHAs |
| INI07 | Restore fails | BLD matrix |
| INI08 | Publish fails | BLD matrix |
| INI09 | Invalid/missing web.config | Requirement |
| INI10 | Passthrough invalid | Required guarantee, no secrets |
| INI11 | Owner does not confirm | Cancelled; provisioned state |
| INI12 | Unauthorized file modifications | Affected paths |
| INI13 | Incorrect /healthz | Endpoint and observed response |
| INI14 | AutoStart failure | Expected/observed |
| INI15 | Initialization verified | Succeeded |

Review e15564b changes to init admission and diagnostics; share virtual workspace and diagnostic mechanisms where applicable.

## Profile-based commands

| Command | Success | Specific failure/rejection (plus transversal matrix) |
|---|---|---|
| profile create | Registered | Invalid name/repo/environment, duplicate, storage |
| profile generate | Preview | Missing/invalid JSON, source, coverage, destinations |
| profile generate --apply | Registered | Duplicate, storage conflict, unverifiable record |
| profile get | Found | Missing, invalid, legacy migration |
| profile list | List including empty | Corrupt/inaccessible storage |
| profile bind | Bound | Missing profile, unauthorized environment, duplicate/invalid binding |
| profile bindings | List | Missing profile, unknown environment, invalid registry |
| version resolve | Tag/object/SHA | SRC, missing profile; distinguish remote object from materialized commit |
| composition inspect | Local topology/order | Invalid directory, CMP |
| composition inspect-tag | Verified topology | SRC/WKS/CMP, missing profile |
| plan | Initial candidate | Missing bindings, occupied destinations, IIS conflicts |
| plan-diff | Install/Conserve/Update/Block | Provenance, integrity, downgrade, incompatibility |
| host check | Observations | Elevation, runtime, ANCM, pool, permissions |
| configuration generate | Templates | Missing/invalid declarations, occupied output, write |
| prepare | Artifacts without deployment | SRC/WKS/CMP/BLD; physical retained path |
| prepare-diff | Selective artifacts/no changes | Blocked/stale plan, changed conserved resources, invalid artifact |
| stage | Revalidated preparation | Stale plan, changed artifact, runtime, permissions, capacity |
| lab bootstrap | Preview | Source, occupied root, ports, certificate |
| lab bootstrap --apply | IIS resources/profile | Partial provisioning, profile write; no app install/start |
| publication list | History including empty | Inaccessible/corrupt journal |
| publication status ID | Historical attempt | Invalid/missing ID, corruption |
| publication diff list | Differential history | Inaccessible/corrupt journal |
| publication diff status ID | Historical attempt | Invalid/missing ID, corruption |
| help / -h / --help / no arguments | Syntax | Unknown command separate |
| scope | Supported guarantees | Unexpected failure |
| --version (proposed) | Build/commit identity | Not yet implemented |

### publish (profile-based)

| ID | Condition | Response |
|---|---|---|
| PUB01 | Missing apply | Reject before effects |
| PUB02 | Noninteractive confirmation | Interactive terminal needed |
| PUB03 | Invalid preparation/plan | Reject |
| PUB04 | Admission rejected | Conflicting resources/history |
| PUB05 | Copy fails before handoff | Recover only within supported guarantees |
| PUB06 | Recovery verified | Failed + PreviousStateRestored within scope |
| PUB07 | Recovery fails | Incident, unrecovered resources |
| PUB08 | Config not confirmed | Cancelled; modifications |
| PUB09 | Startup/migrations possibly executed | Potential effects, no automatic SQL reversal |
| PUB10 | Journal write failure | Stop further effects; reconcile |
| PUB11 | --absolve-iis-status | Files published, IIS not verified |
| PUB12 | Coordinated publication verified | Succeeded |

## Admission evolution

Keep exclusive root execution lock initially. History is evidence, not permanent global prohibition.
- Preparation-only failure + verified absence of conflicting effects: permit.
- Preparation-only failure + unexpected resources: block affected resources.
- Partial provisioning: block incompatible operations; unrelated resources may proceed if independence proven.
- Startup/migration uncertainty: reconcile affected scope.
- Verified recovery: permit within proven scope.
- Successful installation still satisfied: no changes.
- Manually removed resources: recognize divergence; explicit reinitialization policy to be decided.
- Incomplete ledger: reconcile records rather than automatically reinstall.
- Unreadable history: block only where safety cannot be established, potentially the whole root if scope unknown.
- Active lock: reject concurrent operation in same scope.
Review existing StandaloneAdmission before changing behavior.

## Implementation order (proposed)

1. Preserve safe original errors end-to-end; actionable diagnostics (including optional local detailed logs with redaction, bounded size, restricted permissions and retention). Explicitly report diagnostic persistence failures. Never persist tokens, passwords, effective configuration or raw output by default.
2. Define common outcomes, effects, warnings, response renderer and exit contract; cover no-op and successful queries.
3. Replace global historical admission with effect-scoped verification, including preparation-only retry.
4. Unify relevant mechanisms across init, install and profile-based publication.
5. Add Standalone inspection of attempts, diagnostics and verified states; executable identity; address abrupt virtual drive termination.

## Acceptance and verification

Use every matrix ID as a traceable candidate case, map it to actual command/branch and test, distinguish unsupported cases from implemented ones. Reproduce real nested checkout with long paths and missing files. Verify C# error includes safe file/line/message, participant, phase, actual attempt and physical workspace; no IIS change before provisioning; no secrets in output; diagnostic write failure visible. Verify preparation-only failure does not block unrelated composition; partial provisioning still blocks conflicting resources; no-op succeeds; failed attempt query succeeds; ledger write failure does not trigger automatic reinstallation; Windows/IIS integration and regressions. First resolve failing standalone checks on base. No production effects or database choice authorized by this document.

## Open additions / observations

Append new observations here before deciding their implementation. Record observed behavior, expected behavior, evidence, affected commands, proposed acceptance and decision status. This section intentionally starts empty; future ideas are not automatically accepted scope.

### Local execution-root configuration (2026-12-09)

Observed at SERVIU: publisher executable is in the installation root; repeating
--root is redundant. Git was missing and installed machine-wide; portable Node
was placed under .publisher/Tools. Accepted addition: standalone install/init
use the current working directory unless --root is explicit, and read a local
config.yaml from the selected root. CLI overrides file values. A port seed
remains mandatory from one source. Git and Node paths may refer to a local
executable or its containing directory; relative paths resolve against the
installation root. No machine-wide PATH mutation. Git uses its selected executable
for tag discovery and recursive checkout; .NET preparation gets selected
Node/npm and Git directories in its child PATH. No unconditional Node requirement
when no node-path is configured. Configuration cannot authorize apply or contain
credentials or appsettings. Explicit config init creates a private template
without overwriting, preview remains read-only. See [local configuration](standalone-local-configuration.md).

| ID | Condition | Expected response |
|---|---|---|
| CFG01 | Invalid YAML, unknown/duplicate keys or unsupported shape | Reject before credentials, no arbitrary YAML values printed |
| CFG02 | Inaccessible, linked, non-private configuration or creation failure | Explain path/permission requirement; do not modify deployment |
| CFG03 | Invalid configured value | Identify key and admissible format |
| CFG04 | Explicit tool path lacks required executable | Identify key and required executable; no silent fallback |
| CFG05 | No first port from CLI/file | Explain both input sources (ARG02) |
| CFG06 | Config initialization repeated | NoChangesRequired; never overwrite |
| SRC01 | Git missing on ambient executable lookup | Explain install or git-path configuration |
| CFG07 | Node path omitted | Do not block backend-only work; use inherited PATH |

Implementation added on the diagnostics branch; CI and a real portable Node
frontend build remain required evidence. Legacy profile commands are not given
a deployment-root configuration implicitly.

### Realization increment — 2026-12-09

- Corrected config reader build failure CS1739 (ReadAtLeast parameter).
- Standalone apply no-op: verify conserved live observations, health, stable nonsecret files during verification, and ledger under the root lock. Return explicit Option<Guid>.None on success; no attempt or ledger delta. Missing ledger coverage is APP27, not automatic reinstallation.
- Standalone init shares bounded build execution/diagnostics and retains failed physical workspaces. Git failures preserve curated causes; release of an owned init mapping is attempted without hiding original errors.
- Common admission for init and install: new journal targets record pool and port in addition to site and directory. Recognized preparation-only attempts remain admissible subject to fresh target observation. Recognized unresolved provisioning/copy histories before owner handoff can admit only disjoint site/pool/path/port scopes. Legacy incomplete scope, unrecognized history and any handoff/start uncertainty remain conservative blockers. Existing records are not rewritten or deleted.
- Read-only attempt list, attempt status GUID, state list, and --version. Default root is working directory; optional --root PATH. No first-port or credentials for history queries. They report historical evidence, not live health; a failed attempt can be queried successfully.
- Profile prepare/stage/differential preparation present physical retained workspace/artifact paths instead of ephemeral drive paths.
- Evidence: 03a4612 failed build in both CI jobs; subsequent 8eef040 compiled on Ubuntu and ran 299 regression tests, 298 passed; FM009 rejected nullable attempt identity. Replaced with Option<Guid> in the subsequent increment. Final integrated Windows/Ubuntu CI still required.
- Remaining: complete profile-based diagnostic propagation and no-op differential preparation, explicit reconciliation of partial/unknown effects and ledger, cleanup warning semantics and safe abandoned mapping recovery, full per-scenario matrix coverage. No production deployment is authorized.

### Realization increment — profile preparation, ledger and cleanup

The Windows/IIS and Ubuntu integrated run 48219244981 for fc7b383 passed.
This is the last fully verified baseline before this increment.

- Profile commands prepare, prepare-diff, stage and the preparation phase of
  publish preserve curated Git/build errors across Eff. Unclassified external
  errors do not expose raw messages. Failed differential preparation retains
  evidence when an external preparation failure is captured. Full profile
  publication/recovery response classification remains separate.
- StageDifferentialPreparation returns an explicit optional artifact stage:
  when all participants are conserved, repeat the read-only observations and
  require the same complete candidate. No acquisition or artifact construction
  is performed; prepare-diff returns NoChangesRequired. The lower-level
  PrepareDifferentialComposition still requires nonempty selected work.
- Explicit Standalone `install NAME TAG ENV --reconcile-ledger` (mutually
  exclusive with apply and attempt reconciliation). Reacquire pinned source,
  require all targets conserved, recheck provenance, health and file stability
  under the exclusive root lock. Append only missing current verified entries;
  refuse conflicting site, port, pool or directory records or a broken chain.
  No new installation attempt, IIS mutation, appsettings change, or restart.
  Repeating an already satisfied reconciliation creates no ledger node.
  LED01 = inadmissible requested targets; LED02 = contradictory ledger resource;
  LED03 = ledger unavailable/invalid or append failed (inspect before retry).
  New delta operation Reconciled distinguishes present-day reobservation from
  original installation. Older binaries do not understand this new operation:
  do not mix old readers with a ledger on which this explicit action was used.
  No previous nodes are rewritten. This is not a way to reconstruct missing
  historical events or restore deleted participants.
- Workspace cleanup errors after preparation/publication are distinguishable:
  Standalone and init record WorkspaceCleanupWarning instead of pretending
  cleanup was verified; release owned mappings where possible, report physical
  locations, continue final operational verification. Warning persistence
  remains mandatory. A failed final verification still fails the operation.
  On failed attempts release only owned mappings and preserve physical evidence.

Outstanding: reconciliation of partial/unknown provisioning and startup
effects, read-only identification and safe recovery of abandoned SUBST mappings,
profile publication outcomes, finer-grained source/host and per-command
diagnostics, explicit retained diagnostic policy, portable Node real build.
Do not auto-delete unknown workspaces, rewrite corrupt ledger chains, or
infer rollback of application/SQL effects.

The intermediate f043ffe CI failed compilation because Hosting referenced
an internal Grounding type; subsequent commit 3d0ea5d exposes the curated
reason through the public diagnostic and confines exception traversal to
Hosting. Integrated tests for the latest increment must still be checked.

### Realization increment — bounded partial recovery, workspace lease, profile outcomes

- CI 48224588916 compiled both jobs; 311/313 regressions passed on each OS.
  Two profile environment rejection assertions exposed a lost model reason and
  a changed exit contract. PRO01 now preserves the exact known environment
  rejection, with exit 3. No environment is created.
- HTTP partial composition recovery: existing --reconcile-attempt=GUID accepts
  only a strictly recognized preparation/provisioning/copy prefix before
  configuration handoff, with complete original scheme/port/pool/path
  evidence. Prepared set must equal the absent set; surviving participants
  retain independent successful origin evidence and health. Under the root
  lock, require free ports, absent sites/pools and paths, and no contradictory
  ledger entry. The owner removes resources separately; Publisher performs no
  destructive action. Closure proof records PublisherPreHandoffHttpResourcesAbsent
  rather than falsely claiming provisioning never began. Older journals without
  scheme and HTTPS effects remain unsupported; no claim about external database
  or application effects. Init partial reconciliation remains unsupported.
- Workspace lease: write bounded identity record in private temp workspace
  before SUBST, hold live file handle through usage, preserve on uncertain
  acquisition. `workspace list` observes only mappings visible to current
  execution context; `workspace release DRIVE: LEASE_GUID --confirm-stopped`
  requires matching current user private workspace and exclusive inactive
  lease, exact current mapping and owner confirmation that children/other
  processes stopped. Never deletes physical contents. Legacy mappings without
  marker remain unattributed. SUBST has no atomic compare-and-delete, so do
  not perform concurrent manual remapping. Inactive lease does not prove
  child processes exited.
- Profile publication: Work returns stable numeric Error identities in Eff
  for revalidation, admission, verified bounded recovery, failed recovery,
  cancellation, configuration/startup uncertainty and journal failure.
  Hosting projects PUB03/04/06/07/08/09/10 with exits 3/5/6/7; unknown errors
  remain uncertain and raw messages withheld. Profile initial publication
  records WorkspaceCleanupWarning and still requires final health for
  coordinated mode. Files-only mode does not claim IIS verification.
- Source checkout SRC11/SRC12 reports bounded missing/modified paths; preserves
  physical workspace and attempts mapping release. APP11 names missing host
  prerequisites; APP06 requests fresh preview; BLD17 reports required and
  observed disk bytes. APP12/APP23 retain allowlisted PowerShell substage and
  exit code without raw stderr.
- Real Windows IIS fixture now copies an official CI Node distribution into
  the synthetic deployment-local .publisher/Tools, reads local YAML, and
  verifies both node and npm executable identities during an actual .NET
  build and artifact publication without network package dependencies.
- fd834a4 Ubuntu passed. 1953387 Ubuntu passed; Windows 27 initial Standalone
  tests and 322/322 regressions passed, but integrated IIS job cancelled by
  next commit. Latest combined changes require integrated CI and executable
  smoke before they can be called fully verified.

Compatibility: new closure proof, cleanup event and Reconciled ledger
operation are not guaranteed readable by earlier binaries. Preserve original
branch, executable and data; do not switch back after using new journal/state
transitions. No live environment or appsettings touched. Outstanding: general
recovery after configuration/startup, HTTPS residue, init partial recovery,
direct live-workspace process-tree proof, complete per-ID response and
acceptance coverage across all legacy profile commands, detailed diagnostic
retention policy. These cannot be treated as completed by the bounded cases.

Validation follow-up: dab9501 compiled on Ubuntu; 329/330 regressions passed. The previous ordered execution fixture still required cleanup to be the last effect and classified cleanup failure as terminal. Updated the fixture to require post-cleanup health checks and a durable warning, preserving all failure/recovery assertions. Latest integrated CI remains required.
