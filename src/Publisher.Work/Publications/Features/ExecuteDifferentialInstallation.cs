using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

// First differential executor: new Install targets only, no Update, manual
// migration, IIS absolution or automatic modification of conserved resources.
public sealed class ExecuteDifferentialInstallation : Feature<ExecuteDifferentialInstallation,
    ExecuteDifferentialInstallation.Algebra, ExecuteDifferentialInstallation.Request,
    ExecuteDifferentialInstallation.Response>
{
    public interface Algebra : OpenDifferentialAttempt.Algebra, RecordDifferentialEvent.Algebra
    {
        IO<Unit> Revalidate(StagedDifferentialPreparation stage);
        IO<Unit> Copy(DifferentialAttemptManifest.Target selected);
        IO<Unit> ConfirmOwnerConfiguration(StagedDifferentialPreparation stage);
        IO<Unit> Start(DifferentialAttemptManifest.Target selected);
        IO<Unit> VerifyHealth(DifferentialAttemptManifest.Target selected);
        IO<Unit> VerifyConserved(StagedDifferentialPreparation stage);
        IO<Unit> RecoverBeforeHandoff(StagedDifferentialPreparation stage);
        IO<Unit> CleanupWorkspace(PreparationWorkspace workspace);
        IO<bool> CancellationRequested();
    }

    public sealed record Request(StagedDifferentialPreparation Stage);

    public sealed class Response
    {
        private Response(DifferentialPublicationAttempt attempt) => Attempt = attempt;
        public DifferentialPublicationAttempt Attempt { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DifferentialPublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from _ in alg.Revalidate(request.Stage)
        from opened in OpenDifferentialAttempt.Get(new(request.Stage)).RunIO(alg)
        from response in IO.lift(() => Execute(request.Stage, opened.Attempt, alg))
        select response;

    private static Fin<Response> Execute(StagedDifferentialPreparation stage,
        DifferentialPublicationAttempt recorded, Algebra alg)
    {
        var id = recorded.CurrentState.Id;
        bool uncertain = false;

        void Record(PublicationEventKind kind, Option<ApplicationResourceReference> resource)
        {
            try
            {
                recorded = RecordDifferentialEvent.Get(new(id, kind, resource)).Run(alg).Match(
                    Succ: accepted => accepted.Attempt,
                    Fail: _ => throw new JournalFailure());
            }
            catch (Exception) { throw new JournalFailure(); }
        }

        void CheckCancellation()
        {
            if (alg.CancellationRequested().Run())
                throw new OperationCanceledException();
        }

        try
        {
            foreach (var target in recorded.CurrentState.Manifest.Selected)
            {
                CheckCancellation();
                var resource = LanguageExt.Prelude.Some(target.Application.Resource);
                Record(PublicationEventKind.CopyStarted, resource);
                alg.Copy(target).Run();
                Record(PublicationEventKind.CopyVerified, resource);
            }
            CheckCancellation();
            Record(PublicationEventKind.ConfigurationHandoffStarted, Option<ApplicationResourceReference>.None);
            // The operator may now modify effective configuration; no automatic
            // deletion or rollback of this installation is admissible thereafter.
            uncertain = true;
            alg.ConfirmOwnerConfiguration(stage).Run();
            CheckCancellation();
            Record(PublicationEventKind.ConfigurationConfirmed, Option<ApplicationResourceReference>.None);

            foreach (var target in recorded.CurrentState.Manifest.Selected)
            {
                CheckCancellation();
                var resource = LanguageExt.Prelude.Some(target.Application.Resource);
                Record(PublicationEventKind.StartRequested, resource);
                alg.Start(target).Run();
                alg.VerifyHealth(target).Run();
                Record(PublicationEventKind.HealthVerified, resource);
            }

            // Prove every conserved installation still matches source, journal,
            // files, configuration and live health. Never invoke Copy or Start on it.
            CheckCancellation();
            alg.VerifyConserved(stage).Run();
            foreach (var target in recorded.CurrentState.Manifest.Selected)
            {
                CheckCancellation();
                alg.VerifyHealth(target).Run();
            }
            Record(PublicationEventKind.ConservedReverified, Option<ApplicationResourceReference>.None);

            CheckCancellation();
            Record(PublicationEventKind.WorkspaceCleanupStarted, Option<ApplicationResourceReference>.None);
            alg.CleanupWorkspace(recorded.CurrentState.Manifest.Workspace).Run();
            Record(PublicationEventKind.WorkspaceCleanupVerified, Option<ApplicationResourceReference>.None);
            Record(PublicationEventKind.Succeeded, Option<ApplicationResourceReference>.None);
            return NewResponse(recorded);
        }
        catch (JournalFailure)
        {
            return Error.New($"Differential publication {id.Value:D}: journal result is uncertain; stop immediately. Automatic cleanup and recovery are forbidden.");
        }
        catch (Exception ex)
        {
            bool cancelled = ex is OperationCanceledException;
            try
            {
                if (uncertain)
                {
                    Record(PublicationEventKind.InterventionRequired, Option<ApplicationResourceReference>.None);
                    return Error.New($"Differential publication {id.Value:D}: {(cancelled ? "cancelled" : "failed")} after configuration handoff or possible startup; intervention required. Preserved installations were not intentionally modified.");
                }
                Record(cancelled ? PublicationEventKind.CancelledBeforeStartup :
                    PublicationEventKind.FailedBeforeStartup, Option<ApplicationResourceReference>.None);
                Record(PublicationEventKind.RecoveryStarted, Option<ApplicationResourceReference>.None);
                try { alg.RecoverBeforeHandoff(stage).Run(); }
                catch (Exception)
                {
                    Record(PublicationEventKind.InterventionRequired, Option<ApplicationResourceReference>.None);
                    return Error.New($"Differential publication {id.Value:D}: pre-handoff recovery cannot be verified; manual intervention required.");
                }
                Record(PublicationEventKind.RecoveryVerified, Option<ApplicationResourceReference>.None);
                return Error.New($"Differential publication {id.Value:D}: {(cancelled ? "cancelled" : "failed")} before handoff; bounded recovery was verified.");
            }
            catch (JournalFailure)
            {
                return Error.New($"Differential publication {id.Value:D}: journal update became uncertain; stop before further effects.");
            }
        }
    }

    private sealed class JournalFailure : Exception;
}
