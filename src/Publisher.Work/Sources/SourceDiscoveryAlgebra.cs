using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Sources;

public sealed class SourceDiscoveryAlgebra(
    Func<RepositoryReference, IO<ImmutableArray<RemoteTagObservation>>> readTags,
    Func<ResolvedPublicationTag, IO<VerifiedCompositionObservation>> inspect) : InspectCompositionSource.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => readTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => inspect(version);
}
