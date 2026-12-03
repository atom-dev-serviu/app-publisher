using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Prerequisites.Features;

public sealed class CheckStagedPrerequisites : Feature<CheckStagedPrerequisites, CheckStagedPrerequisites.Algebra,
    CheckStagedPrerequisites.Request, CheckStagedPrerequisites.Response>
{
    public interface Algebra
    {
        IO<HostPrerequisiteObservation> ObserveHost(InitialInstallationCandidate plan);
        IO<ArtifactRuntimeObservation> ObserveRuntime(PreparedComposition preparation);
    }
    public sealed record Request(StagedInitialInstallation Stage);
    public sealed class Response
    {
        private Response(HostPrerequisites host, ArtifactRuntimeCompatibility runtime)
        { Host = host; Runtime = runtime; }
        public HostPrerequisites Host { get; }
        public ArtifactRuntimeCompatibility Runtime { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(HostPrerequisites host, ArtifactRuntimeCompatibility runtime);
    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from host in alg.ObserveHost(request.Stage.Plan)
        from acceptedHost in HostPrerequisites.Transform(new(request.Stage.Plan, host))
        from observed in alg.ObserveRuntime(request.Stage.Preparation)
        from acceptedRuntime in ArtifactRuntimeCompatibility.Transform(new(request.Stage.Preparation, observed))
        select NewResponse(acceptedHost, acceptedRuntime);
}
