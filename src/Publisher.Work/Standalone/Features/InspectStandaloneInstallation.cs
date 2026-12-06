using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Standalone.Features;

// Preview obtains verified source identity and two-way target evidence before
// any installation effect. No profile lookup or saved deployment mapping.
public sealed class InspectStandaloneInstallation : Feature<InspectStandaloneInstallation,
    InspectStandaloneInstallation.Algebra, InspectStandaloneInstallation.Request,
    InspectStandaloneInstallation.Response>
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
        private Response(StandaloneCoincidence coincidence) => Coincidence = coincidence;
        public StandaloneCoincidence Coincidence { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(StandaloneCoincidence coincidence);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from source in InspectCompositionSource.Get(new(request.Repository, request.Tag)).RunIO(alg)
        from plan in StandaloneInstallationPlan.Transform(new(source.Composition, request.Environment,
            request.Root, request.FirstPort, request.HttpsCertificate))
        from evidence in alg.Observe(plan)
        from coincidence in StandaloneCoincidence.Transform(new(plan, evidence))
        select NewResponse(coincidence);
}
