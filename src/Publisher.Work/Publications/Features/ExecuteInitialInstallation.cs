using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

// The caller supplies a staged candidate, not arbitrary source/destination paths.
// The execution adapter establishes operational preconditions. Effective
// application configuration belongs to the operator, not Publisher.
public sealed class ExecuteInitialInstallation : Feature<ExecuteInitialInstallation, ExecuteInitialInstallation.Algebra,
    ExecuteInitialInstallation.Request, ExecuteInitialInstallation.Response>
{
    public interface Algebra : OpenPublicationAttempt.Algebra, RecordPublicationEvent.Algebra
    {
        IO<Unit> Revalidate(StagedInitialInstallation stage);
        IO<Unit> Copy(PlannedApplication target, PreparedApplication artifact);
        IO<Unit> ConfirmOwnerConfiguration(StagedInitialInstallation stage);
        IO<Unit> Start(PlannedApplication target);
        IO<Unit> VerifyHealth(PlannedApplication target);
        IO<Unit> RecoverBeforeStartup(StagedInitialInstallation stage);
        IO<Unit> CleanupWorkspace(PreparationWorkspace workspace);
        IO<bool> CancellationRequested();
    }

    public sealed record Request(StagedInitialInstallation Stage);
    public sealed class Response
    {
        private Response(PublicationAttempt attempt) => Attempt = attempt;
        public PublicationAttempt Attempt { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        // One deferred boundary interprets admission and execution failures.
        // Journal write failures deliberately bypass automatic recovery.
        from result in IO.lift(() => AdmitAndExecute(request.Stage, alg))
        select result;

    private static Fin<Response> AdmitAndExecute(StagedInitialInstallation stage, Algebra alg)
    {
        try { alg.Revalidate(stage).Run(); }
        catch (Exception)
        {
            return Error.New(InitialPublicationFailures.RevalidationRejected,
                "Publication preconditions no longer hold or could not be verified. No deployment was requested; run a fresh stage.");
        }
        Fin<OpenPublicationAttempt.Response> opened;
        try { opened = OpenPublicationAttempt.Get(new(stage)).Run(alg); }
        catch (Exception)
        {
            return Error.New(InitialPublicationFailures.AdmissionRejected,
                "Publication journal admission could not be verified. No deployment was requested; inspect recorded attempts.");
        }
        return opened.Match(Succ: value => Execute(stage, value.Attempt, alg),
            Fail: _ => Fin.Fail<Response>(Error.New(InitialPublicationFailures.AdmissionRejected,
                "Publication attempt could not be exclusively registered. No deployment was requested; inspect recorded attempts.")));
    }

    private static Fin<Response> Execute(StagedInitialInstallation stage, PublicationAttempt attempt, Algebra alg)
    {
        var id = attempt.CurrentState.Id;
        bool recoveryBlocked = false;
        void Record(PublicationEventKind kind, Option<ApplicationResourceReference> resource)
        {
            try
            {
                attempt = RecordPublicationEvent.Get(new(id, kind, resource)).Run(alg).Match(
                    Succ: r => r.Attempt, Fail: _ => throw new JournalFailure());
            }
            catch (Exception) { throw new JournalFailure(); }
        }

        void CheckCancellation()
        {
            if (alg.CancellationRequested().Run()) throw new OperationCanceledException();
        }

        try
        {
            foreach (var app in stage.Plan.Applications)
            {
                CheckCancellation();
                var artifact = stage.Preparation.Applications.Single(a => a.Application == app.Application);
                var resource = LanguageExt.Prelude.Some(app.Application.Resource);
                Record(PublicationEventKind.CopyStarted, resource);
                // If IIS status is unverified we cannot rule out an external
                // worker seeing the copied files. Never infer safe rollback.
                if (stage.Plan.IisStatusAbsolved) recoveryBlocked = true;
                alg.Copy(app, artifact).Run();
                Record(PublicationEventKind.CopyVerified, resource);
            }
            if (!stage.Plan.IisStatusAbsolved)
            {
                CheckCancellation();
                Record(PublicationEventKind.ConfigurationHandoffStarted, Option<ApplicationResourceReference>.None);
                // The operator can now modify the destination configuration.
                // Even if startup never happens, those files are no longer ours to delete.
                recoveryBlocked = true;
                alg.ConfirmOwnerConfiguration(stage).Run();
                CheckCancellation();
                Record(PublicationEventKind.ConfigurationConfirmed, Option<ApplicationResourceReference>.None);
                foreach (var app in stage.Plan.Applications)
                {
                    CheckCancellation();
                    var resource = LanguageExt.Prelude.Some(app.Application.Resource);
                    Record(PublicationEventKind.StartRequested, resource);
                    recoveryBlocked = true;
                    alg.Start(app).Run();
                    alg.VerifyHealth(app).Run();
                    Record(PublicationEventKind.HealthVerified, resource);
                }
                // Recheck the entire set after the last dependency starts.
                foreach (var app in stage.Plan.Applications)
                {
                    CheckCancellation();
                    alg.VerifyHealth(app).Run();
                }
            }
            CheckCancellation();
            Record(PublicationEventKind.WorkspaceCleanupStarted, Option<ApplicationResourceReference>.None);
            bool cleaned;
            try { alg.CleanupWorkspace(stage.Preparation.Workspace).Run(); cleaned = true; }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { cleaned = false; }
            Record(cleaned ? PublicationEventKind.WorkspaceCleanupVerified : PublicationEventKind.WorkspaceCleanupWarning,
                Option<ApplicationResourceReference>.None);
            if (!stage.Plan.IisStatusAbsolved)
                foreach (var app in stage.Plan.Applications)
                {
                    CheckCancellation();
                    alg.VerifyHealth(app).Run();
                }
            Record(stage.Plan.IisStatusAbsolved ? PublicationEventKind.FilesPublished : PublicationEventKind.Succeeded,
                Option<ApplicationResourceReference>.None);
            return NewResponse(attempt);
        }
        catch (JournalFailure)
        {
            return Error.New(InitialPublicationFailures.JournalUncertain,
                $"Publication {id.Value:D}: journal write failed or its result is uncertain; stop and reconcile. No further installation or recovery effects were attempted.");
        }
        catch (Exception error)
        {
            // Never publish raw process, HTTP, source or SQL errors.
            bool cancelled = error is OperationCanceledException;
            string lastPhase = attempt.LastRecordedPhase;
            try
            {
                if (recoveryBlocked)
                {
                    Record(PublicationEventKind.InterventionRequired, Option<ApplicationResourceReference>.None);
                    var possibleStartup = attempt.StartupMayHaveOccurred;
                    var code = possibleStartup
                        ? cancelled ? InitialPublicationFailures.CancelledWithPossibleStartup : InitialPublicationFailures.StartupMayHaveOccurred
                        : cancelled ? InitialPublicationFailures.CancelledAfterHandoff : InitialPublicationFailures.HandoffRequiresIntervention;
                    return Error.New(code, $"Publication {id.Value:D}: {(cancelled ? "cancelled" : "failed")} after " +
                        (possibleStartup ? "possible startup or unverified IIS copy intent" : "owner configuration handoff") +
                        $" (last phase: {lastPhase}); explicit intervention required. No automatic recovery or database rollback.");
                }
                Record(cancelled ? PublicationEventKind.CancelledBeforeStartup : PublicationEventKind.FailedBeforeStartup,
                    Option<ApplicationResourceReference>.None);
                Record(PublicationEventKind.RecoveryStarted, Option<ApplicationResourceReference>.None);
                try { alg.RecoverBeforeStartup(stage).Run(); }
                catch (Exception)
                {
                    Record(PublicationEventKind.InterventionRequired, Option<ApplicationResourceReference>.None);
                    return Error.New(InitialPublicationFailures.RecoveryUncertain,
                        $"Publication {id.Value:D}: pre-start recovery could not be verified; explicit intervention required.");
                }
                Record(PublicationEventKind.RecoveryVerified, Option<ApplicationResourceReference>.None);
                return Error.New(cancelled ? InitialPublicationFailures.CancelledAndRecovered : InitialPublicationFailures.PreviousStateRestored,
                    $"Publication {id.Value:D}: {(cancelled ? "cancelled" : "failed")} before startup (last phase: {lastPhase}); bounded recovery verified. Publication did not succeed.");
            }
            catch (JournalFailure)
            {
                return Error.New(InitialPublicationFailures.JournalUncertain,
                    $"Publication {id.Value:D}: journal update failed or is uncertain; stop and reconcile.");
            }
        }
    }

    private sealed class JournalFailure : Exception;
}
