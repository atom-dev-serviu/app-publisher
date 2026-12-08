using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

public sealed class ReconcileStandaloneAttempt : Feature<ReconcileStandaloneAttempt,
    ReconcileStandaloneAttempt.Algebra, ReconcileStandaloneAttempt.Request, ReconcileStandaloneAttempt.Response>
{
    public interface Algebra : InspectStandaloneDifferentialInstallation.Algebra
    {
        IO<Guid> CloseBeforeProvisioning(StandaloneDifferentialCandidate candidate, Guid attemptId);
    }

    public sealed record Request(InspectStandaloneDifferentialInstallation.Request Inspection, Guid AttemptId);
    public sealed class Response
    {
        private Response(Guid attemptId) => AttemptId = attemptId;
        public Guid AttemptId { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Guid attemptId);

    public static Eff<Algebra, Response> Get(Request request) =>
        from valid in request.AttemptId != Guid.Empty ? Fin.Succ(unit) :
            Fin.Fail<Unit>(Error.New("Reconciliation requires an explicit nonempty attempt identity."))
        from alg in runtime<Algebra>()
        from inspected in InspectStandaloneDifferentialInstallation.Get(request.Inspection).RunIO(alg)
        from admissible in !inspected.Candidate.HasBlocks && inspected.Candidate.RequiresChanges
            ? Fin.Succ(unit)
            : Fin.Fail<Unit>(Error.New("Reconciliation requires verified conserved or absent targets and at least one new target."))
        from id in alg.CloseBeforeProvisioning(inspected.Candidate, request.AttemptId)
        select NewResponse(id);
}
