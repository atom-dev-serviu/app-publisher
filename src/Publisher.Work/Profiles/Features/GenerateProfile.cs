using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class GenerateProfile : Feature<GenerateProfile, GenerateProfile.Algebra, GenerateProfile.Request, GenerateProfile.Response>
{
    public interface Algebra : InspectCompositionSource.Algebra;
    public sealed record Request(ProfileName Name, RepositoryReference Repository, PublicationTag Tag, ProfileGenerationInput Configuration);
    public sealed class Response
    {
        private Response(GeneratedProfile profile) => Profile = profile;
        public GeneratedProfile Profile { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(GeneratedProfile profile);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from source in InspectCompositionSource.Get(new(request.Repository, request.Tag)).RunIO(alg)
        from profile in GeneratedProfile.Transform(new(request.Name, source.Composition, request.Configuration))
        select NewResponse(profile);
}
