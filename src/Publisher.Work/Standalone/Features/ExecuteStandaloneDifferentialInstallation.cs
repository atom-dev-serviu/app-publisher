using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

// Only selected new targets may be provisioned. The Grounding adapter must
// reacquire source, hold the Standalone root journal lock, reobserve IIS and
// verify all conserved health/integrity before and after any external mutation.
public sealed class ExecuteStandaloneDifferentialInstallation : Feature<
    ExecuteStandaloneDifferentialInstallation, ExecuteStandaloneDifferentialInstallation.Algebra,
    ExecuteStandaloneDifferentialInstallation.Request, ExecuteStandaloneDifferentialInstallation.Response>
{
    public interface Algebra : InspectStandaloneDifferentialInstallation.Algebra
    {
        IO<Guid> InstallDifferential(StandaloneDifferentialCandidate candidate);
        IO<Unit> VerifyConservedOnly(StandaloneDifferentialCandidate candidate);
    }

    public sealed record Request(InspectStandaloneDifferentialInstallation.Request Inspection);

    public sealed class Response
    {
        private Response(Option<Guid> attemptId) => AttemptId = attemptId;
        public Option<Guid> AttemptId { get; }
        public bool NoChangesRequired => AttemptId.IsNone;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Option<Guid> attemptId);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from inspected in InspectStandaloneDifferentialInstallation.Get(request.Inspection).RunIO(alg)
        from admissible in !inspected.Candidate.HasBlocks &&
            (inspected.Candidate.RequiresChanges || inspected.Candidate.AllConserved)
            ? Fin.Succ(unit)
            : Fin.Fail<Unit>(Error.New("Standalone plan blocked: " + string.Join("; ",
                inspected.Candidate.Decisions.Where(d => d.Operation == DifferentialOperationKind.Block)
                    .Select(d => d.Target.SiteName + ": " + d.Explanation))))
        from id in inspected.Candidate.AllConserved
            ? alg.VerifyConservedOnly(inspected.Candidate).Map(_ => Option<Guid>.None)
            : alg.InstallDifferential(inspected.Candidate).Map(value => LanguageExt.Prelude.Some(value))
        select NewResponse(id);
}
