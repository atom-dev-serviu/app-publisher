using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

// A standalone differential preview does not require or write saved profiles.
// Source is verified before original IIS provenance is reused across Compositions.
public sealed class InspectStandaloneDifferentialInstallation : Feature<
    InspectStandaloneDifferentialInstallation, InspectStandaloneDifferentialInstallation.Algebra,
    InspectStandaloneDifferentialInstallation.Request, InspectStandaloneDifferentialInstallation.Response>
{
    public interface Algebra : InspectCompositionSource.Algebra
    {
        IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan);
    }

    public sealed record Request(RepositoryReference Repository, PublicationTag Tag,
        DeploymentEnvironment Environment, WindowsInstallDirectory Root,
        LaboratoryPort FirstPort, Option<LocalHttpsCertificateReference> HttpsCertificate = default);

    public sealed class Response
    {
        private Response(StandaloneDifferentialCandidate candidate) => Candidate = candidate;
        public StandaloneDifferentialCandidate Candidate { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(StandaloneDifferentialCandidate candidate);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from source in InspectCompositionSource.Get(new(request.Repository, request.Tag)).RunIO(alg)
        from desired in StandaloneInstallationPlan.Transform(new(source.Composition,
            request.Environment, request.Root, request.FirstPort, request.HttpsCertificate))
        from discovery in alg.Observe(desired)
        from reconciled in StandaloneDifferentialCandidate.ReconcilePorts(desired, discovery)
        from current in alg.Observe(reconciled)
        from candidate in StandaloneDifferentialCandidate.Transform(new(reconciled, current))
        select NewResponse(candidate);
}
