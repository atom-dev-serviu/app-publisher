using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles.Features;

namespace Publisher.Work.Profiles;

public sealed class BindingAlgebra(GetProfile.Algebra profiles,
    Func<DeploymentBinding, IO<bool>> bind,
    Func<ProfileName, DeploymentEnvironment, IO<ImmutableArray<DeploymentBinding>>> list)
    : BindApplication.Algebra, ListBindings.Algebra
{
    public IO<Option<Profile>> Find(ProfileName name) => profiles.Find(name);
    public IO<bool> TryBind(DeploymentBinding binding) => bind(binding);
    public IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => list(profile, environment);
}
