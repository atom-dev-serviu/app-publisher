using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Sources.Features;

public sealed class InspectTaggedComposition : Feature<InspectTaggedComposition, InspectTaggedComposition.Algebra,
    InspectTaggedComposition.Request, InspectTaggedComposition.Response>
{
    public interface Algebra : ResolvePublicationTag.Algebra
    {
        IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version);
    }
    public sealed record Request(ProfileName ProfileName, PublicationTag Tag);
    public sealed class Response
    {
        private Response(VersionedComposition composition) => Composition = composition;
        public VersionedComposition Composition { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(VersionedComposition composition);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from resolved in ResolvePublicationTag.Get(new(request.ProfileName, request.Tag)).RunIO(alg)
        from observation in alg.InspectTagged(resolved.Version)
        from composition in VersionedComposition.Transform(new(resolved.Version, observation))
        select NewResponse(composition);
}
