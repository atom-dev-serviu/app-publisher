using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Laboratory.Features;

public sealed class PlanLaboratoryProfile : Feature<PlanLaboratoryProfile, PlanLaboratoryProfile.Algebra,
    PlanLaboratoryProfile.Request, PlanLaboratoryProfile.Response>
{
    public interface Algebra : InspectCompositionSource.Algebra;
    public sealed record Request(Profile Profile, PublicationTag Tag, WindowsInstallDirectory Root, LaboratoryPort FirstPort, Option<LocalHttpsCertificateReference> HttpsCertificate = default);
    public sealed class Response
    {
        private Response(LaboratoryProfilePlan plan) => Plan = plan;
        public LaboratoryProfilePlan Plan { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(LaboratoryProfilePlan plan);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from discovered in InspectCompositionSource.Get(new(request.Profile.Repository, request.Tag)).RunIO(alg)
        from plan in LaboratoryProfilePlan.Transform(new(request.Profile, discovered.Composition, request.Root, request.FirstPort, request.HttpsCertificate))
        select NewResponse(plan);
}
