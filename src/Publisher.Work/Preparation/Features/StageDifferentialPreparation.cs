using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Planning.Features;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Publications.Features;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Preparation.Features;

// The initial read-only plan gates preparation. After preparing selected
// artifacts, every source/binding/history/IIS/file/health claim is checked anew.
public sealed class StageDifferentialPreparation : Feature<StageDifferentialPreparation,
    StageDifferentialPreparation.Algebra, StageDifferentialPreparation.Request,
    StageDifferentialPreparation.Response>
{
    public interface Algebra : PlanDifferentialPublication.Algebra, PrepareDifferentialComposition.Algebra
    {
        IO<ImmutableArray<ArtifactObservation>> ObserveArtifacts(PreparedDifferentialComposition preparation);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment);
    public sealed class Response
    {
        private Response(StagedDifferentialPreparation stage) => Stage = stage;
        public StagedDifferentialPreparation Stage { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(StagedDifferentialPreparation stage);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from initial in PlanDifferentialPublication.Get(new(request.Profile, request.Tag, request.Environment)).RunIO(alg)
        from prepared in PrepareDifferentialComposition.Get(new(initial.Plan)).RunIO(alg)
        from inspected in InspectTaggedComposition.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from confirmed in ListBindings.Get(new(request.Profile, request.Environment)).RunIO(alg)
        from matchingBindings in DeploymentBindingSet.Transform(new(request.Profile, request.Environment,
            inspected.Composition.Topology, confirmed.Bindings))
        from _ in inspected.Composition == initial.Plan.Objective && matchingBindings == initial.Plan.Bindings
            ? Fin.Succ(LanguageExt.Prelude.unit)
            : Fin.Fail<Unit>(Error.New("Verified source or authorized profile bindings changed during differential preparation."))
        from recorded in ListPublicationAttempts.Get(new()).RunIO(alg)
        from iis in alg.ObserveIis(matchingBindings)
        from installed in alg.ObserveInstalled(inspected.Composition, matchingBindings, recorded.Attempts)
        from current in DifferentialPublicationCandidate.Transform(new(inspected.Composition, matchingBindings,
            recorded.Attempts, iis, installed))
        from artifacts in alg.ObserveArtifacts(prepared.Preparation)
        from staged in StagedDifferentialPreparation.Transform(new(prepared.Preparation, current, iis, artifacts))
        select NewResponse(staged);
}
