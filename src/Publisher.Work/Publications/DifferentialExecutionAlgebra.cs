using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications.Features;

namespace Publisher.Work.Publications;

public sealed class DifferentialExecutionAlgebra(DifferentialJournalAlgebra journal,
    Func<StagedDifferentialPreparation, IO<Unit>> revalidate,
    Func<DifferentialAttemptManifest.Target, IO<Unit>> copy,
    Func<StagedDifferentialPreparation, IO<Unit>> confirmConfiguration,
    Func<DifferentialAttemptManifest.Target, IO<Unit>> start,
    Func<DifferentialAttemptManifest.Target, IO<Unit>> verifyHealth,
    Func<StagedDifferentialPreparation, IO<Unit>> verifyConserved,
    Func<StagedDifferentialPreparation, IO<Unit>> recover,
    Func<PreparationWorkspace, IO<Unit>> cleanup,
    Func<IO<bool>> cancelled) : ExecuteDifferentialInstallation.Algebra
{
    public IO<Guid> NewId() => journal.NewId();
    public IO<DateTimeOffset> Now() => journal.Now();
    public IO<bool> TryCreate(DifferentialPublicationAttempt attempt) => journal.TryCreate(attempt);
    public IO<Option<DifferentialPublicationAttempt>> Find(PublicationAttemptId id) => journal.Find(id);
    public IO<bool> TryAdvance(DifferentialPublicationAttempt old, DifferentialPublicationAttempt next) =>
        journal.TryAdvance(old, next);
    public IO<Unit> Revalidate(StagedDifferentialPreparation stage) => revalidate(stage);
    public IO<Unit> Copy(DifferentialAttemptManifest.Target target) => copy(target);
    public IO<Unit> ConfirmOwnerConfiguration(StagedDifferentialPreparation stage) => confirmConfiguration(stage);
    public IO<Unit> Start(DifferentialAttemptManifest.Target target) => start(target);
    public IO<Unit> VerifyHealth(DifferentialAttemptManifest.Target target) => verifyHealth(target);
    public IO<Unit> VerifyConserved(StagedDifferentialPreparation stage) => verifyConserved(stage);
    public IO<Unit> RecoverBeforeHandoff(StagedDifferentialPreparation stage) => recover(stage);
    public IO<Unit> CleanupWorkspace(PreparationWorkspace workspace) => cleanup(workspace);
    public IO<bool> CancellationRequested() => cancelled();
}
