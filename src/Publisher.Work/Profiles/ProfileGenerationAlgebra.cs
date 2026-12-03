using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources.Features;

namespace Publisher.Work.Profiles;

public sealed class ProfileGenerationAlgebra(InspectCompositionSource.Algebra source) : GenerateProfile.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => source.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => source.InspectTagged(version);
}

public sealed class GeneratedProfileRegistryAlgebra(Func<GeneratedProfile, IO<bool>> create) : RegisterGeneratedProfile.Algebra
{
    public IO<bool> TryCreateConfigured(GeneratedProfile profile) => create(profile);
}
