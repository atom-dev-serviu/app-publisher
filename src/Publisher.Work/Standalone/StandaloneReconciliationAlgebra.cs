using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Standalone.Features;

namespace Publisher.Work.Standalone;

public sealed class StandaloneReconciliationAlgebra(
    InspectStandaloneDifferentialInstallation.Algebra inspection,
    Func<StandaloneDifferentialCandidate, Guid, IO<Guid>> close,
    Func<StandaloneDifferentialCandidate, IO<int>>? reconcileLedger = null)
    : ReconcileStandaloneAttempt.Algebra, ReconcileStandaloneLedger.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
        inspection.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
        inspection.InspectTagged(version);
    public IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan) => inspection.Observe(plan);
    public IO<Guid> CloseBeforeProvisioning(StandaloneDifferentialCandidate candidate, Guid attemptId) =>
        close(candidate, attemptId);
    public IO<int> ReconcileLedger(StandaloneDifferentialCandidate candidate) =>
        reconcileLedger is null
            ? IO.lift<int>(() => throw new InvalidOperationException("Ledger reconciliation adapter is required."))
            : reconcileLedger(candidate);
}
