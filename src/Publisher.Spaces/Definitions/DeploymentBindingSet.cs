using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record DeploymentBindingSet : DiscreteSpace<DeploymentBindingSet>, Transformable<DeploymentBindingSet.Input, DeploymentBindingSet>
{
    public readonly record struct Input(ProfileName Profile, DeploymentEnvironment Environment, CompositionTopology Topology,
        ImmutableArray<DeploymentBinding> Bindings);

    private DeploymentBindingSet(Input input)
    {
        Profile = input.Profile;
        Environment = input.Environment;
        Topology = input.Topology;
        Bindings = LanguageExt.Prelude.Seq<DeploymentBinding>(input.Bindings.OrderBy(x => x.Resource.Value, StringComparer.Ordinal).ToArray());
    }
    public ProfileName Profile { get; }
    public DeploymentEnvironment Environment { get; }
    public CompositionTopology Topology { get; }
    public Seq<DeploymentBinding> Bindings { get; }

    public static Fin<DeploymentBindingSet> Transform(Input input)
    {
        if (input.Profile is null || input.Environment is null || input.Topology is null || input.Bindings.IsDefault)
            return Error.New("Incomplete operational binding set.");
        return EnvironmentConfiguration.Transform(new(input.Profile, input.Environment, input.Bindings))
            .Bind(_ => RequireCoverage(input));
    }

    private static Fin<DeploymentBindingSet> RequireCoverage(Input input)
    {
        var expected = input.Topology.Applications.Select(a => a.Resource).ToHashSet();
        var actual = input.Bindings.Select(b => b.Resource).ToArray();
        if (actual.Distinct().Count() != actual.Length || !expected.SetEquals(actual))
            return Error.New("Bindings must cover all and only the discovered applications: missing or unexpected resource.");
        if (input.Bindings.Select(b => b.Application.SiteName + b.Application.VirtualPath)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != actual.Length)
            return Error.New("Multiple resources share an IIS application identity.");
        if (input.Bindings.Select(b => b.Address.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != actual.Length)
            return Error.New("Multiple resources share an application base address.");
        return new DeploymentBindingSet(input);
    }
}
