using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications.Features;

namespace Publisher.Work.Publications;

public sealed class InstallationExecutionAlgebra(PublicationJournalAlgebra journal,
    Func<StagedInitialInstallation, IO<Unit>> revalidate,
    Func<PlannedApplication, PreparedApplication, IO<Unit>> copy,
    Func<PlannedApplication, IO<Unit>> start,
    Func<PlannedApplication, IO<Unit>> verifyHealth,
    Func<StagedInitialInstallation, IO<Unit>> recover,
    Func<PreparationWorkspace, IO<Unit>> cleanup,
    Func<IO<bool>> cancelled,
    Func<StagedInitialInstallation, IO<Unit>>? confirmConfiguration = null) : ExecuteInitialInstallation.Algebra
{
    public IO<Guid> NewId() => journal.NewId();
    public IO<DateTimeOffset> Now() => journal.Now();
    public IO<bool> TryCreate(PublicationAttempt attempt) => journal.TryCreate(attempt);
    public IO<Option<PublicationAttempt>> Find(PublicationAttemptId id) => journal.Find(id);
    public IO<bool> TryAdvance(PublicationAttempt expected, PublicationAttempt proposed) => journal.TryAdvance(expected, proposed);
    public IO<Unit> Revalidate(StagedInitialInstallation stage) => revalidate(stage);
    public IO<Unit> Copy(PlannedApplication target, PreparedApplication artifact) => copy(target, artifact);
    public IO<Unit> ConfirmOwnerConfiguration(StagedInitialInstallation stage) => confirmConfiguration is null
        ? IO.lift<Unit>(() => throw new InvalidOperationException("Explicit owner configuration confirmation is required."))
        : confirmConfiguration(stage);
    public IO<Unit> Start(PlannedApplication target) => start(target);
    public IO<Unit> VerifyHealth(PlannedApplication target) => verifyHealth(target);
    public IO<Unit> RecoverBeforeStartup(StagedInitialInstallation stage) => recover(stage);
    public IO<Unit> CleanupWorkspace(PreparationWorkspace workspace) => cleanup(workspace);
    public IO<bool> CancellationRequested() => cancelled();
}
