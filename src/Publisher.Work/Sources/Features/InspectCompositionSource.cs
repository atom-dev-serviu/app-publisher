using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Sources.Features;

// Source inspection does not require the profile to have been registered yet.
public sealed class InspectCompositionSource : Feature<InspectCompositionSource, InspectCompositionSource.Algebra,
    InspectCompositionSource.Request, InspectCompositionSource.Response>
{
    public interface Algebra
    {
        IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository);
        IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version);
    }
    public sealed record Request(RepositoryReference Repository, PublicationTag Tag);
    public sealed class Response
    {
        private Response(VersionedComposition composition) => Composition = composition;
        public VersionedComposition Composition { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(VersionedComposition composition);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from observed in alg.ReadTags(request.Repository)
        from version in ResolvedPublicationTag.Transform(new(request.Repository, request.Tag, observed))
        from checkout in alg.InspectTagged(version)
        from composition in VersionedComposition.Transform(new(version, checkout))
        select NewResponse(composition);
}
