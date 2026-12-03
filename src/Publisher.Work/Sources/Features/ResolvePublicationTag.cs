using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using VSlices.Work;

namespace Publisher.Work.Sources.Features;

public sealed class ResolvePublicationTag : Feature<ResolvePublicationTag, ResolvePublicationTag.Algebra,
    ResolvePublicationTag.Request, ResolvePublicationTag.Response>
{
    public interface Algebra : GetProfile.Algebra
    {
        IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository);
    }

    public sealed record Request(ProfileName ProfileName, PublicationTag Tag);
    public sealed class Response
    {
        private Response(ResolvedPublicationTag version) => Version = version;
        public ResolvedPublicationTag Version { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(ResolvedPublicationTag version);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from profile in GetProfile.Get(new(request.ProfileName)).RunIO(alg)
        from observed in alg.ReadTags(profile.Profile.Repository)
        from resolved in ResolvedPublicationTag.Transform(new(profile.Profile.Repository, request.Tag, observed))
        select NewResponse(resolved);
}
