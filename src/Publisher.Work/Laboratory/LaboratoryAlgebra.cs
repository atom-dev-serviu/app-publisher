using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Sources.Features;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Profiles.Features;

namespace Publisher.Work.Laboratory;

public sealed class LaboratoryAlgebra(InspectCompositionSource.Algebra composition, CreateProfile.Algebra create,
    BindApplication.Algebra bind, ListBindings.Algebra list,
    Func<LaboratoryProfilePlan, IO<Unit>> provision)
    : PlanLaboratoryProfile.Algebra, BootstrapLaboratoryProfile.Algebra
{
    public IO<ImmutableArray<RemoteTagObservation>> ReadTags(RepositoryReference repository) => composition.ReadTags(repository);
    public IO<VerifiedCompositionObservation> InspectTagged(ResolvedPublicationTag version) => composition.InspectTagged(version);
    public IO<bool> TryCreate(Profile profile) => create.TryCreate(profile);
    public IO<Option<Profile>> Find(ProfileName name) => bind.Find(name);
    public IO<bool> TryBind(DeploymentBinding binding) => bind.TryBind(binding);
    public IO<ImmutableArray<DeploymentBinding>> ListExisting(ProfileName profile, DeploymentEnvironment environment) =>
        list.List(profile, environment);
    public IO<Unit> ProvisionNewIisResources(LaboratoryProfilePlan plan) => provision(plan);
}
