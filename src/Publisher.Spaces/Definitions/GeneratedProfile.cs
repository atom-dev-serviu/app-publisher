using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Complete proposed profile derived from a verified source. No IIS creation,
// DNS changes, certificate installation or publication authorization.
public sealed record GeneratedProfile : DiscreteSpace<GeneratedProfile>, Transformable<GeneratedProfile.Input, GeneratedProfile>
{
    public readonly record struct Input(ProfileName Name, VersionedComposition Composition, ProfileGenerationInput Configuration);

    private GeneratedProfile(Profile profile, VersionedComposition composition, Seq<DeploymentBindingSet> environments)
    {
        Profile = profile;
        Composition = composition;
        Environments = environments;
    }

    public Profile Profile { get; }
    public VersionedComposition Composition { get; }
    public Seq<DeploymentBindingSet> Environments { get; }

    public static Fin<GeneratedProfile> Transform(Input input)
    {
        if (input.Name is null || input.Composition is null || input.Configuration?.Environments is not { Length: > 0 } configured)
            return Error.New("Profile generation requires at least one environment.");
        if (configured.Any(e => e is null)) return Error.New("Missing environment configuration.");
        var environments = ImmutableArray.CreateBuilder<DeploymentEnvironment>();
        var errors = new List<string>();
        foreach (var configuration in configured)
            DeploymentEnvironment.Transform(new(configuration.Environment)).Match(
                Succ: e => { environments.Add(e); return true; }, Fail: e => { errors.Add(e.ToString()); return false; });
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        return Profile.Transform(new(input.Name, input.Composition.Version.Repository, environments.ToImmutable()))
            .Bind(profile => Generate(profile, input.Composition, configured));
    }

    private static Fin<GeneratedProfile> Generate(Profile profile, VersionedComposition composition, EnvironmentGenerationInput[] configured)
    {
        var sets = new List<DeploymentBindingSet>();
        var errors = new List<string>();
        foreach (var environment in profile.Environments)
        {
            var configuration = configured.Single(c => c.Environment == environment.Value);
            BuildEnvironment(profile, composition.Topology, environment, configuration).Match(
                Succ: set => { sets.Add(set); return true; },
                Fail: e => { errors.Add(environment.Value + ": " + e); return false; });
        }
        return errors.Count == 0
            ? Fin.Succ(new GeneratedProfile(profile, composition, LanguageExt.Prelude.Seq<DeploymentBindingSet>(sets.ToArray())))
            : Fin.Fail<GeneratedProfile>(Error.New(string.Join(Environment.NewLine, errors)));
    }

    private static Fin<DeploymentBindingSet> BuildEnvironment(Profile profile, CompositionTopology topology,
        DeploymentEnvironment environment, EnvironmentGenerationInput configuration)
    {
        var overrides = configuration.Overrides ?? new Dictionary<string, ApplicationOverride>(StringComparer.Ordinal);
        var names = topology.Applications.Select(a => a.Resource.Value).ToHashSet(StringComparer.Ordinal);
        if (overrides.Any(o => !names.Contains(o.Key) || o.Value is null))
            return Error.New("Overrides must refer to discovered application resources.");
        var bindings = ImmutableArray.CreateBuilder<DeploymentBinding>();
        var errors = new List<string>();
        foreach (var app in topology.Applications)
        {
            var change = overrides.GetValueOrDefault(app.Resource.Value);
            var defaults = configuration.Defaults;
            var binding =
                from site in Expand(change?.SiteName, defaults?.SiteNamePattern, profile, environment, app.Resource, "site name")
                from poolName in Expand(change?.ApplicationPool, defaults?.ApplicationPoolPattern, profile, environment, app.Resource, "application pool")
                from virtualPath in Expand(change?.VirtualPath, defaults?.VirtualPathPattern, profile, environment, app.Resource, "virtual path")
                from url in Expand(change?.BaseAddress, defaults?.BaseAddressPattern, profile, environment, app.Resource, "base address")
                from physical in Physical(change?.PhysicalPath, defaults?.PhysicalRoot, app.Resource)
                from iis in IisApplicationReference.Transform(new(site, virtualPath))
                from pool in IisApplicationPoolReference.Transform(new(poolName))
                from address in ApplicationBaseAddress.Transform(new(url))
                from accepted in DeploymentBinding.Transform(new(profile.Name, environment, app.Resource, iis, address, physical, pool))
                select accepted;
            binding.Match(Succ: b => { bindings.Add(b); return true; },
                Fail: e => { errors.Add(app.Resource.Value + ": " + e); return false; });
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        return DeploymentBindingSet.Transform(new(profile.Name, environment, topology, bindings.ToImmutable()));
    }

    // Overrides are literal. Only defaults expand the three documented placeholders.
    private static Fin<string> Expand(string? value, string? pattern, Profile profile,
        DeploymentEnvironment environment, ApplicationResourceReference resource, string field)
    {
        var expanded = value ?? pattern?.Replace("{profile}", profile.Name.Value, StringComparison.Ordinal)
            .Replace("{environment}", environment.Value.ToLowerInvariant(), StringComparison.Ordinal)
            .Replace("{resource}", resource.Value, StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(expanded) || expanded.Contains('{') || expanded.Contains('}')
            ? Fin.Fail<string>(Error.New("Missing or unsupported " + field + " convention."))
            : Fin.Succ(expanded);
    }

    private static Fin<WindowsInstallDirectory> Physical(string? value, string? root, ApplicationResourceReference resource) =>
        value is not null
            ? WindowsInstallDirectory.Transform(new(value))
            : WindowsInstallDirectory.Transform(new(root!))
                .Bind(directory => WindowsInstallDirectory.Transform(new(directory.Value + "\\" + resource.Value)));
}
