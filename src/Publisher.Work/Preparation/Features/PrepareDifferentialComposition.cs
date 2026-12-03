using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Preparation.Features;

// Consumes a verified read-only candidate. Only Install/Update applications
// reach Restore, Build or Publish; Conserve never receives a preparation effect.
public sealed class PrepareDifferentialComposition : Feature<PrepareDifferentialComposition,
    PrepareDifferentialComposition.Algebra, PrepareDifferentialComposition.Request,
    PrepareDifferentialComposition.Response>
{
    public interface Algebra : PrepareApplication.Algebra
    {
        IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version);
    }
    public sealed record Request(DifferentialPublicationCandidate Candidate);
    public sealed class Response
    {
        private Response(PreparedDifferentialComposition preparation) => Preparation = preparation;
        public PreparedDifferentialComposition Preparation { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PreparedDifferentialComposition preparation);

    public static Eff<Algebra, Response> Get(Request request) =>
        from scope in DifferentialPreparationScope.Transform(new(request.Candidate))
        from alg in runtime<Algebra>()
        from source in alg.Acquire(scope.Candidate.Objective.Version)
        from workspace in PreparationWorkspace.Transform(new(scope.Candidate.Objective.Version, source))
        from _ in workspace.Composition == scope.Candidate.Objective
            ? Fin.Succ(LanguageExt.Prelude.unit)
            : Fin.Fail<Unit>(Error.New("Acquired Composition changed after differential planning; preparation was aborted."))
        from artifacts in PrepareSelected(workspace, scope.Selected, scope.Candidate.Bindings.Environment)
        from accepted in PreparedDifferentialComposition.Transform(new(scope, workspace, artifacts))
        select NewResponse(accepted);

    private static Eff<Algebra, ImmutableArray<PreparedApplication>> PrepareSelected(
        PreparationWorkspace workspace, Seq<CompositionApplication> selected,
        DeploymentEnvironment environment)
    {
        var apps = selected.ToArray();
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
