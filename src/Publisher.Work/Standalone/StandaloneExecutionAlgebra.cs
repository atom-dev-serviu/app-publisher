using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Standalone.Features;

namespace Publisher.Work.Standalone;

public sealed class StandaloneExecutionAlgebra(
    InspectStandaloneInstallation.Algebra inspection,
    Func<StandaloneInstallationPlan, IO<Guid>> install,
    Func<StandaloneDifferentialCandidate, IO<Guid>>? installDifferential = null,
    Func<StandaloneDifferentialCandidate, IO<Unit>>? verifyConserved = null)
    : ExecuteStandaloneInstallation.Algebra, ExecuteStandaloneDifferentialInstallation.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
        inspection.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
        inspection.InspectTagged(version);
    public IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan) =>
        inspection.Observe(plan);
    public IO<Guid> Install(StandaloneInstallationPlan plan) => install(plan);
    public IO<Guid> InstallDifferential(StandaloneDifferentialCandidate candidate) =>
        installDifferential is null
            ? IO.lift<Guid>(() => throw new InvalidOperationException("A differential Standalone execution adapter is required."))
            : installDifferential(candidate);

    public IO<Unit> VerifyConservedOnly(StandaloneDifferentialCandidate candidate) =>
        verifyConserved is null
            ? IO.lift<Unit>(() => throw new InvalidOperationException("A no-change Standalone verification adapter is required."))
            : verifyConserved(candidate);
}
