using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// An explicitly configured environment can be assembled incrementally.
// Empty or partial bindings are not an installation authorization.
public sealed record EnvironmentConfiguration : DiscreteSpace<EnvironmentConfiguration>,
    Transformable<EnvironmentConfiguration.Input, EnvironmentConfiguration>
{
    public readonly record struct Input(ProfileName Profile, DeploymentEnvironment Environment,
        ImmutableArray<DeploymentBinding> Bindings);

    private EnvironmentConfiguration(Input input)
    {
        Profile = input.Profile;
        Environment = input.Environment;
        Bindings = LanguageExt.Prelude.Seq<DeploymentBinding>(input.Bindings
            .OrderBy(b => b.Resource.Value, StringComparer.Ordinal).ToArray());
    }

    public ProfileName Profile { get; }
    public DeploymentEnvironment Environment { get; }
    public Seq<DeploymentBinding> Bindings { get; }

    public static Fin<EnvironmentConfiguration> Transform(Input input)
    {
        if (input.Profile is null || input.Environment is null || input.Bindings.IsDefault ||
            input.Bindings.Any(b => b is null || b.Profile != input.Profile || b.Environment != input.Environment))
            return Error.New("Environment configuration contains missing or mismatched bindings.");
        if (input.Bindings.Select(b => b.Resource).Distinct().Count() != input.Bindings.Length)
            return Error.New("An application may be configured only once per environment.");
        if (input.Bindings.Select(b => b.Application.SiteName + b.Application.VirtualPath)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != input.Bindings.Length ||
            input.Bindings.Select(b => b.Address.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != input.Bindings.Length)
            return Error.New("Environment configuration contains conflicting IIS application identities or base addresses.");
        for (int i = 0; i < input.Bindings.Length; i++)
            for (int j = i + 1; j < input.Bindings.Length; j++)
                if (input.Bindings[i].Destination.ContainsOrEquals(input.Bindings[j].Destination.Value) ||
                    input.Bindings[j].Destination.ContainsOrEquals(input.Bindings[i].Destination.Value))
                    return Error.New("Environment configuration contains overlapping authorized destinations.");
        return new EnvironmentConfiguration(input);
    }
}
