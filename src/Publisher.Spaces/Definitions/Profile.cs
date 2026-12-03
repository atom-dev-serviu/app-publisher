using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Registration only. Operational completeness is a separate contextual decision.
public sealed record Profile : DiscreteSpace<Profile>, Transformable<Profile.Input, Profile>
{
    public readonly record struct Input(ProfileName Name, RepositoryReference Repository);
    private Profile(ProfileName name, RepositoryReference repository)
    {
        Name = name;
        Repository = repository;
    }

    public ProfileName Name { get; }
    public RepositoryReference Repository { get; }

    public static Fin<Profile> Transform(Input input) =>
        input.Name is null || input.Repository is null
            ? Error.New("A profile requires an accepted name and repository reference.")
            : new Profile(input.Name, input.Repository);
}
