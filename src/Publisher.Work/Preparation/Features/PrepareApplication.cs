using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Preparation.Features;

public sealed class PrepareApplication : Feature<PrepareApplication, PrepareApplication.Algebra,
    PrepareApplication.Request, PrepareApplication.Response>
{
    public interface Algebra
    {
        IO<Unit> Restore(PreparationWorkspace workspace, CompositionApplication application, DeploymentEnvironment environment);
        IO<Unit> Build(PreparationWorkspace workspace, CompositionApplication application, DeploymentEnvironment environment);
        IO<ArtifactObservation> Publish(PreparationWorkspace workspace, CompositionApplication application, DeploymentEnvironment environment);
    }
    public sealed record Request(PreparationWorkspace Workspace, CompositionApplication Application, DeploymentEnvironment Environment);
    public sealed class Response
    {
        private Response(PreparedApplication artifact) => Artifact = artifact;
        public PreparedApplication Artifact { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PreparedApplication artifact);

    public static Eff<Algebra, Response> Get(Request request)
    {
        if (!request.Workspace.Composition.Topology.Applications.Any(a => a == request.Application))
            return Error.New("Application is not part of the verified workspace.");
        return from alg in runtime<Algebra>()
               from _ in alg.Restore(request.Workspace, request.Application, request.Environment)
               from __ in alg.Build(request.Workspace, request.Application, request.Environment)
               from evidence in alg.Publish(request.Workspace, request.Application, request.Environment)
               from accepted in PreparedApplication.Transform(new(request.Workspace, request.Application, request.Environment, evidence))
               select NewResponse(accepted);
    }
}
