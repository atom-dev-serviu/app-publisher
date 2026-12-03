using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Compositions.Features;

public sealed class DiscoverComposition : Feature<DiscoverComposition, DiscoverComposition.Algebra,
    DiscoverComposition.Request, DiscoverComposition.Response>
{
    public interface Algebra { IO<AppHostObservation> Inspect(LocalSourceDirectory source); }
    public sealed record Request(LocalSourceDirectory Source);
    public sealed class Response
    {
        private Response(CompositionTopology topology) => Topology = topology;
        public CompositionTopology Topology { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(CompositionTopology topology);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from observation in alg.Inspect(request.Source)
        from topology in CompositionTopology.Transform(new(observation))
        select NewResponse(topology);
}
