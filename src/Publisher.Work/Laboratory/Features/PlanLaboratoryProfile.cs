using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Compositions.Features;
using VSlices.Work;

namespace Publisher.Work.Laboratory.Features;

public sealed class PlanLaboratoryProfile : Feature<PlanLaboratoryProfile, PlanLaboratoryProfile.Algebra,
    PlanLaboratoryProfile.Request, PlanLaboratoryProfile.Response>
{
    public interface Algebra : DiscoverComposition.Algebra;
    public sealed record Request(Profile Profile, LocalSourceDirectory Source, WindowsInstallDirectory Root, LaboratoryPort FirstPort);
    public sealed class Response
    {
        private Response(LaboratoryProfilePlan plan) => Plan = plan;
        public LaboratoryProfilePlan Plan { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(LaboratoryProfilePlan plan);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from discovered in DiscoverComposition.Get(new(request.Source)).RunIO(alg)
        from plan in LaboratoryProfilePlan.Transform(new(request.Profile, discovered.Topology, request.Root, request.FirstPort))
        select NewResponse(plan);
}
