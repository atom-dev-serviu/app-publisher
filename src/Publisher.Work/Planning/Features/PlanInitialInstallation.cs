using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Planning.Features;

public sealed class PlanInitialInstallation : Feature<PlanInitialInstallation, PlanInitialInstallation.Algebra,
    PlanInitialInstallation.Request, PlanInitialInstallation.Response>
{
    public interface Algebra : InspectTaggedComposition.Algebra, ListBindings.Algebra
    {
        IO<IisEnvironmentObservation> Observe(DeploymentBindingSet bindings);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment, bool AbsolveIisStatus = false);
    public sealed class Response
    {
        private Response(InitialInstallationCandidate plan) => Plan = plan;
        public InitialInstallationCandidate Plan { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(InitialInstallationCandidate plan);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from bindings in ListBindings.Get(new(request.Profile, request.Environment)).RunIO(alg)
        from source in InspectTaggedComposition.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from accepted in DeploymentBindingSet.Transform(new(request.Profile, request.Environment, source.Composition.Topology, bindings.Bindings))
        from observation in alg.Observe(accepted)
        from plan in InitialInstallationCandidate.Transform(new(source.Composition, accepted, observation, request.AbsolveIisStatus))
        select NewResponse(plan);
}
