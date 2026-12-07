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
    }

    public sealed record Request(InspectStandaloneDifferentialInstallation.Request Inspection);

    public sealed class Response
    {
        private Response(Guid attemptId) => AttemptId = attemptId;
        public Guid AttemptId { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Guid attemptId);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from inspected in InspectStandaloneDifferentialInstallation.Get(request.Inspection).RunIO(alg)
        from admissible in !inspected.Candidate.HasBlocks && inspected.Candidate.RequiresChanges
            ? Fin.Succ(unit)
            : Fin.Fail<Unit>(Error.New("Differential installation has blocked targets or no new application; no mutation is authorized."))
        from id in alg.InstallDifferential(inspected.Candidate)
        select NewResponse(id);
}
