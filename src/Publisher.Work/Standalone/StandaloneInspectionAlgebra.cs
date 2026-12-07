using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using Publisher.Work.Standalone.Features;

namespace Publisher.Work.Standalone;

public sealed class StandaloneInspectionAlgebra(
    InspectCompositionSource.Algebra source,
    Func<StandaloneInstallationPlan, IO<StandaloneIisObservation>> observe)
    : InspectStandaloneInstallation.Algebra, InspectStandaloneDifferentialInstallation.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) =>
        source.ReadTags(repository);

    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) =>
        source.InspectTagged(version);

    public IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan) => observe(plan);
}
