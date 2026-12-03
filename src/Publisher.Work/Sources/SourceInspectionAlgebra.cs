using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Sources;

public sealed class SourceInspectionAlgebra(ResolvePublicationTag.Algebra sources,
    Func<ResolvedPublicationTag, IO<VerifiedCompositionObservation>> inspect) : InspectTaggedComposition.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => sources.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => sources.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => inspect(version);
}
