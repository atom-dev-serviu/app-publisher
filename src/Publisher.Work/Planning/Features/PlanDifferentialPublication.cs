using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Publications.Features;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Planning.Features;

// Read-only candidate: a successful response never means a deployment was authorized.
public sealed class PlanDifferentialPublication : Feature<PlanDifferentialPublication,
    PlanDifferentialPublication.Algebra, PlanDifferentialPublication.Request, PlanDifferentialPublication.Response>
{
    public interface Algebra : InspectTaggedComposition.Algebra, ListBindings.Algebra, ListPublicationAttempts.Algebra
    {
        IO<IisEnvironmentObservation> ObserveIis(DeploymentBindingSet bindings);
        IO<ImmutableArray<ObservedInstalledApplication>> ObserveInstalled(VersionedComposition objective,
            DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history);
    }

    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment);

    public sealed class Response
    {
        private Response(DifferentialPublicationCandidate plan) => Plan = plan;
        public DifferentialPublicationCandidate Plan { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DifferentialPublicationCandidate plan);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from configured in ListBindings.Get(new(request.Profile, request.Environment)).RunIO(alg)
        from verified in InspectTaggedComposition.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from bindings in DeploymentBindingSet.Transform(new(request.Profile, request.Environment,
            verified.Composition.Topology, configured.Bindings))
        from recorded in ListPublicationAttempts.Get(new()).RunIO(alg)
        from iis in alg.ObserveIis(bindings)
        from installed in alg.ObserveInstalled(verified.Composition, bindings, recorded.Attempts)
        from plan in DifferentialPublicationCandidate.Transform(new(verified.Composition, bindings,
            recorded.Attempts, iis, installed))
        select NewResponse(plan);
}
