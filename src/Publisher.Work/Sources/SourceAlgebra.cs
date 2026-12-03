using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Sources;

public sealed class SourceAlgebra(GetProfile.Algebra profiles,
    Func<RepositoryReference, IO<ImmutableArray<RemoteTagObservation>>> readTags)
    : ResolvePublicationTag.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => profiles.Find(name);
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => readTags(repository);
}
