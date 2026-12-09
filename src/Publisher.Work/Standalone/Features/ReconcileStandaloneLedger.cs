using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

// Explicit reconciliation of missing historical records, not an installation
// or a repair of contradictory state. No provisioning capability is exposed.
public sealed class ReconcileStandaloneLedger : Feature<ReconcileStandaloneLedger,
    ReconcileStandaloneLedger.Algebra, ReconcileStandaloneLedger.Request, ReconcileStandaloneLedger.Response>
{
    public interface Algebra : InspectStandaloneDifferentialInstallation.Algebra
    {
        IO<int> ReconcileLedger(StandaloneDifferentialCandidate candidate);
    }

    public sealed record Request(InspectStandaloneDifferentialInstallation.Request Inspection);
    public sealed class Response
    {
        private Response(int addedParticipants) => AddedParticipants = addedParticipants;
        public int AddedParticipants { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(int addedParticipants);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from inspected in InspectStandaloneDifferentialInstallation.Get(request.Inspection).RunIO(alg)
        from admissible in inspected.Candidate.AllConserved && !inspected.Candidate.HasBlocks
            ? Fin.Succ(unit)
            : Fin.Fail<Unit>(Error.New("Ledger reconciliation requires all requested targets to have matching successful installation provenance."))
        from added in alg.ReconcileLedger(inspected.Candidate)
        select NewResponse(added);
}
