using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using Publisher.Work.Standalone.Features;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

// Admission is based on a fresh observation. The Grounding installation
// adapter must revalidate and journal before the first installation effect.
public sealed class ExecuteStandaloneInstallation : Feature<ExecuteStandaloneInstallation,
    ExecuteStandaloneInstallation.Algebra, ExecuteStandaloneInstallation.Request,
    ExecuteStandaloneInstallation.Response>
{
    public interface Algebra : InspectStandaloneInstallation.Algebra
    {
        IO<Guid> Install(StandaloneInstallationPlan plan);
    }

    public sealed record Request(InspectStandaloneInstallation.Request Inspection);

    public sealed class Response
    {
        private Response(Guid attemptId) => AttemptId = attemptId;
        public Guid AttemptId { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Guid attemptId);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from inspected in InspectStandaloneInstallation.Get(request.Inspection).RunIO(alg)
        from admitted in inspected.Coincidence.AllCreation
            ? Fin.Succ(unit)
            : Fin.Fail<Unit>(Error.New("Standalone installation is not a clean initial-creation candidate; existing installations are never updated."))
        from attemptId in alg.Install(inspected.Coincidence.Plan)
        select NewResponse(attemptId);
}
