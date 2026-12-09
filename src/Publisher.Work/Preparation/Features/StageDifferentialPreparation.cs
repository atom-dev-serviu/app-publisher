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
        private Response(DifferentialPublicationCandidate candidate, Option<StagedDifferentialPreparation> stage)
        { Candidate = candidate; Stage = stage; }
        public DifferentialPublicationCandidate Candidate { get; }
        public Option<StagedDifferentialPreparation> Stage { get; }
        public bool NoChangesRequired => Stage.IsNone;
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DifferentialPublicationCandidate candidate, Option<StagedDifferentialPreparation> stage);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from initial in PlanDifferentialPublication.Get(new(request.Profile, request.Tag, request.Environment)).RunIO(alg)
        from admissible in !initial.Plan.HasBlocks
            ? Fin.Succ(LanguageExt.Prelude.unit)
            : Fin.Fail<Unit>(Error.New("Differential preparation requires a candidate without Block decisions."))
        from result in (initial.Plan.RequiresChanges
            ? StageChanges(request, initial.Plan)
            : VerifyNoChanges(request, initial.Plan)).RunIO(alg)
        select result;

    // Do not fabricate an empty artifact stage. The successful absence of
    // preparation is a separate, freshly reobserved outcome.
    private static Eff<Algebra, Response> VerifyNoChanges(Request request, DifferentialPublicationCandidate initial) =>
        from alg in runtime<Algebra>()
        from current in PlanDifferentialPublication.Get(new(request.Profile, request.Tag, request.Environment)).RunIO(alg)
        from valid in !current.Plan.HasBlocks && !current.Plan.RequiresChanges && current.Plan == initial
            ? Fin.Succ(LanguageExt.Prelude.unit)
            : Fin.Fail<Unit>(Error.New("Conserved installations or source requirements changed during no-change verification."))
        select NewResponse(current.Plan, Option<StagedDifferentialPreparation>.None);

    private static Eff<Algebra, Response> StageChanges(Request request, DifferentialPublicationCandidate initial) =>
        from alg in runtime<Algebra>()
        from prepared in PrepareDifferentialComposition.Get(new(initial)).RunIO(alg)
        from inspected in InspectTaggedComposition.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from confirmed in ListBindings.Get(new(request.Profile, request.Environment)).RunIO(alg)
        from matchingBindings in DeploymentBindingSet.Transform(new(request.Profile, request.Environment,
            inspected.Composition.Topology, confirmed.Bindings))
        from _ in inspected.Composition == initial.Objective && matchingBindings == initial.Bindings
            ? Fin.Succ(LanguageExt.Prelude.unit)
            : Fin.Fail<Unit>(Error.New("Verified source or authorized profile bindings changed during differential preparation."))
        from recorded in ListPublicationAttempts.Get(new()).RunIO(alg)
        from iis in alg.ObserveIis(matchingBindings)
        from installed in alg.ObserveInstalled(inspected.Composition, matchingBindings, recorded.Attempts)
        from current in DifferentialPublicationCandidate.Transform(new(inspected.Composition, matchingBindings,
            recorded.Attempts, iis, installed))
        from artifacts in alg.ObserveArtifacts(prepared.Preparation)
        from staged in StagedDifferentialPreparation.Transform(new(prepared.Preparation, current, iis, artifacts))
        select NewResponse(current, LanguageExt.Prelude.Some(staged));
}
