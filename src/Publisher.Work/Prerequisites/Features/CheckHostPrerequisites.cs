using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using VSlices.Work;

namespace Publisher.Work.Prerequisites.Features;

public sealed class CheckHostPrerequisites : Feature<CheckHostPrerequisites, CheckHostPrerequisites.Algebra,
    CheckHostPrerequisites.Request, CheckHostPrerequisites.Response>
{
    public interface Algebra : PlanInitialInstallation.Algebra
    {
        IO<HostPrerequisiteObservation> ObserveHost(InitialInstallationCandidate plan);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment, bool AbsolveIisStatus = false);
    public sealed class Response
    {
        private Response(HostPrerequisites evidence) => Evidence = evidence;
        public HostPrerequisites Evidence { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(HostPrerequisites evidence);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from plan in PlanInitialInstallation.Get(new(request.Profile, request.Tag, request.Environment, request.AbsolveIisStatus)).RunIO(alg)
        from observed in alg.ObserveHost(plan.Plan)
        from accepted in HostPrerequisites.Transform(new(plan.Plan, observed))
        select NewResponse(accepted);
}
