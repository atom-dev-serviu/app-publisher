using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Preparation.Features;

public sealed class PrepareComposition : Feature<PrepareComposition, PrepareComposition.Algebra,
    PrepareComposition.Request, PrepareComposition.Response>
{
    public interface Algebra : ResolvePublicationTag.Algebra, PrepareApplication.Algebra
    {
        IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment);
    public sealed class Response
    {
        private Response(PreparedComposition preparation) => Preparation = preparation;
        public PreparedComposition Preparation { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PreparedComposition preparation);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from profile in Publisher.Work.Profiles.Features.GetProfile.Get(new(request.Profile)).RunIO(alg)
        from _ in profile.Profile.RequireEnvironment(request.Environment)
        from resolved in ResolvePublicationTag.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from observed in alg.Acquire(resolved.Version)
        from workspace in PreparationWorkspace.Transform(new(resolved.Version, observed))
        from prepared in PrepareAll(workspace, request.Environment)
        from accepted in PreparedComposition.Transform(new(workspace, request.Environment, prepared))
        select NewResponse(accepted);

    private static Eff<Algebra, ImmutableArray<PreparedApplication>> PrepareAll(PreparationWorkspace workspace, DeploymentEnvironment environment)
    {
        var apps = workspace.Composition.Topology.StartupOrder
            .Select(resource => workspace.Composition.Topology.Applications.Single(a => a.Resource == resource)).ToArray();
        var result = from alg in runtime<Algebra>()
                     from first in PrepareApplication.Get(new(workspace, apps[0], environment)).RunIO(alg)
                     select ImmutableArray.Create(first.Artifact);
        foreach (var app in apps.Skip(1))
        {
            var prior = result;
            result = from accumulated in prior
                     from alg in runtime<Algebra>()
                     from next in PrepareApplication.Get(new(workspace, app, environment)).RunIO(alg)
                     select accumulated.Add(next.Artifact);
        }
        return result;
    }
}
