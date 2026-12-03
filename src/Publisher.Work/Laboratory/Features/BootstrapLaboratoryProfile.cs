using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles.Features;
using VSlices.Work;

namespace Publisher.Work.Laboratory.Features;

public sealed class BootstrapLaboratoryProfile : Feature<BootstrapLaboratoryProfile, BootstrapLaboratoryProfile.Algebra,
    BootstrapLaboratoryProfile.Request, BootstrapLaboratoryProfile.Response>
{
    public interface Algebra : CreateProfile.Algebra, BindApplication.Algebra
    {
        IO<ImmutableArray<DeploymentBinding>> ListExisting(ProfileName profile, DeploymentEnvironment environment);
        IO<Unit> ProvisionNewIisResources(LaboratoryProfilePlan plan);
    }
    public sealed record Request(LaboratoryProfilePlan Plan);
    public sealed class Response
    {
        private Response(LaboratoryProfilePlan plan) => Plan = plan;
        public LaboratoryProfilePlan Plan { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(LaboratoryProfilePlan plan);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from existing in alg.Find(request.Plan.Profile.Name)
        from _ in existing.Match<Fin<Unit>>(
            Some: _ => Error.New("Profile already exists. Laboratory bootstrap will not overwrite or adopt it."),
            None: () => Fin.Succ(unit))
        from bindings in alg.ListExisting(request.Plan.Profile.Name, DeploymentEnvironment.Staging)
        from productionBindings in alg.ListExisting(request.Plan.Profile.Name, DeploymentEnvironment.Production)
        from __ in bindings.IsEmpty && productionBindings.IsEmpty ? Fin.Succ(unit) : Fin.Fail<Unit>(Error.New("Existing bindings conflict with a new laboratory profile."))
        // Grounding rechecks all names, ports, paths before making changes.
        from ___ in alg.ProvisionNewIisResources(request.Plan)
        from created in CreateProfile.Get(new(request.Plan.Profile)).RunIO(alg)
        from ____ in BindAll(request.Plan.Targets.Select(t => t.Binding))
        select NewResponse(request.Plan);

    private static Eff<Algebra, Unit> BindAll(IEnumerable<DeploymentBinding> bindings)
    {
        Eff<Algebra, Unit> result = from _ in runtime<Algebra>() select unit;
        foreach (var binding in bindings)
        {
            var prior = result;
            result = from _ in prior
                     from alg in runtime<Algebra>()
                     from bound in BindApplication.Get(new(binding)).RunIO(alg)
                     select unit;
        }
        return result;
    }
}
