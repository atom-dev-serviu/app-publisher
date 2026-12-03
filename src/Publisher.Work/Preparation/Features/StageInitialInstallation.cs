using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using VSlices.Work;

namespace Publisher.Work.Preparation.Features;

public sealed class StageInitialInstallation : Feature<StageInitialInstallation, StageInitialInstallation.Algebra,
    StageInitialInstallation.Request, StageInitialInstallation.Response>
{
    public interface Algebra : PlanInitialInstallation.Algebra, PrepareComposition.Algebra
    {
        IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedComposition preparation);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment, bool AbsolveIisStatus = false);
    public sealed class Response
    {
        private Response(StagedInitialInstallation stage) => Stage = stage;
        public StagedInitialInstallation Stage { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(StagedInitialInstallation stage);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from plan in PlanInitialInstallation.Get(new(request.Profile, request.Tag, request.Environment, request.AbsolveIisStatus)).RunIO(alg)
        from prepared in PrepareComposition.Get(new(request.Profile, request.Tag, request.Environment)).RunIO(alg)
        from currentTargets in alg.Observe(plan.Plan.Bindings)
        from currentArtifacts in alg.ObserveArtifacts(prepared.Preparation)
        from accepted in StagedInitialInstallation.Transform(new(plan.Plan, prepared.Preparation, currentTargets, currentArtifacts))
        select NewResponse(accepted);
}
