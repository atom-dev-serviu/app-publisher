using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Compositions.Features;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Profiles.Features;

namespace Publisher.Work.Laboratory;

public sealed class LaboratoryAlgebra(DiscoverComposition.Algebra composition, CreateProfile.Algebra create,
    BindApplication.Algebra bind, ListBindings.Algebra list,
    Func<LaboratoryProfilePlan, IO<Unit>> provision)
    : PlanLaboratoryProfile.Algebra, BootstrapLaboratoryProfile.Algebra
{
    public IO<AppHostObservation> Inspect(LocalSourceDirectory source) => composition.Inspect(source);
    public IO<bool> TryCreate(Profile profile) => create.TryCreate(profile);
    public IO<Option<Profile>> Find(ProfileName name) => bind.Find(name);
    public IO<bool> TryBind(DeploymentBinding binding) => bind.TryBind(binding);
    public IO<ImmutableArray<DeploymentBinding>> ListExisting(ProfileName profile, DeploymentEnvironment environment) =>
        list.List(profile, environment);
    public IO<Unit> ProvisionNewIisResources(LaboratoryProfilePlan plan) => provision(plan);
}
