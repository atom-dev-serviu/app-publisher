using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A registration must explicitly select at least one environment.
// Complete operational coverage depends on the versioned Composition.
public sealed record Profile : DiscreteSpace<Profile>, Transformable<Profile.Input, Profile>
{
    public readonly record struct Input(ProfileName Name, RepositoryReference Repository,
        ImmutableArray<DeploymentEnvironment> Environments);
    private Profile(Input input)
    {
        Name = input.Name;
        Repository = input.Repository;
        Environments = LanguageExt.Prelude.Seq<DeploymentEnvironment>(
            input.Environments.OrderBy(e => e.Value, StringComparer.Ordinal).ToArray());
    }

    public ProfileName Name { get; }
    public RepositoryReference Repository { get; }
    public Seq<DeploymentEnvironment> Environments { get; }

    public static Fin<Profile> Transform(Input input)
    {
        if (input.Name is null || input.Repository is null || input.Environments.IsDefaultOrEmpty ||
            input.Environments.Any(e => e is null || !DeploymentEnvironment.All.Any(known => known == e)))
            return Error.New("A profile requires a name, repository and at least one configured environment.");
        if (input.Environments.Distinct().Count() != input.Environments.Length)
            return Error.New("Profile environments must not be duplicated.");
        return new Profile(input);
    }

    public Fin<DeploymentEnvironment> RequireEnvironment(DeploymentEnvironment environment) =>
        Environments.Any(e => e == environment)
            ? Fin.Succ(environment)
            : Fin.Fail<DeploymentEnvironment>(Error.New("Requested environment is not configured for this profile."));
}
