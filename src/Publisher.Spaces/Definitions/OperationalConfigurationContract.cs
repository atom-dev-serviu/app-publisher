using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Accepted declaration tied to the verified source, not a claim that the
// application honors the provider or that settings have been supplied.
public sealed record OperationalConfigurationContract : DiscreteSpace<OperationalConfigurationContract>,
    Transformable<OperationalConfigurationContract.Input, OperationalConfigurationContract>
{
    public readonly record struct Input(VersionedComposition Composition, OperationalConfigurationDeclaration Declaration);
    public sealed record PublicSetting(ConfigurationVariableReference Variable, string Value);
    public sealed record EndpointSetting(ConfigurationVariableReference Variable, ApplicationResourceReference Target);
    public sealed record Member(ApplicationResourceReference Resource, ConfigurationVariableReference Variable);
    public sealed record ApplicationRequirements(ApplicationResourceReference Resource,
        Seq<ConfigurationVariableReference> Required, Seq<PublicSetting> PublicValues,
        Seq<EndpointSetting> Endpoints, Seq<ConfigurationVariableReference> SqlConnections)
    {
        public IEnumerable<ConfigurationVariableReference> Variables => Required
            .Concat(PublicValues.Select(v => v.Variable)).Concat(Endpoints.Select(v => v.Variable)).Concat(SqlConnections);
    }
    private OperationalConfigurationContract(VersionedComposition composition, Seq<ApplicationRequirements> applications,
        Seq<Seq<Member>> sharedValues)
    {
        Composition = composition;
        Applications = applications;
        SharedValues = sharedValues;
    }
    public VersionedComposition Composition { get; }
    public Seq<ApplicationRequirements> Applications { get; }
    public Seq<Seq<Member>> SharedValues { get; }
    public int SqlConnectionCount => Applications.Sum(a => a.SqlConnections.Count());

    public static Fin<OperationalConfigurationContract> Transform(Input input)
    {
        if (input.Composition is null || input.Declaration is null || input.Declaration.Format != 1 ||
            input.Declaration.Applications.IsDefault || input.Declaration.SharedValues.IsDefault)
            return Error.New("Missing or unsupported source-owned operational configuration declaration.");
        var topology = input.Composition.Topology;
        var resources = topology.Applications.Select(a => a.Resource.Value).ToHashSet(StringComparer.Ordinal);
        var raw = input.Declaration.Applications;
        if (raw.Any(a => a is null) || raw.Select(a => a.Resource).Distinct(StringComparer.Ordinal).Count() != raw.Length ||
            !resources.SetEquals(raw.Select(a => a.Resource)))
            return Error.New("Operational configuration must cover exactly the discovered applications.");
        var applications = new List<ApplicationRequirements>();
        foreach (var application in topology.Applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal))
        {
            var declaration = raw.Single(a => a.Resource == application.Resource.Value);
            var accepted = BuildApplication(application, declaration, topology);
            if (accepted.IsFail) return accepted.Match<Fin<OperationalConfigurationContract>>(
                Succ: _ => throw new InvalidOperationException(), Fail: e => Fin.Fail<OperationalConfigurationContract>(e));
            applications.Add(accepted.Match(Succ: a => a, Fail: e => throw new InvalidOperationException(e.ToString())));
        }
        var shared = new List<Seq<Member>>();
        var seenMembers = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in input.Declaration.SharedValues)
        {
            if (group is null || group.Members.IsDefault || group.Members.Length < 2 || group.Members.Any(m => m is null))
                return Error.New("Shared configuration requires at least two declared member variables.");
            var members = new List<Member>();
            foreach (var entry in group.Members)
            {
                var app = applications.SingleOrDefault(a => a.Resource.Value == entry.Resource);
                var key = app?.Required.FirstOrDefault(v => v.Value.Equals(entry.Variable, StringComparison.OrdinalIgnoreCase));
                if (app is null || key is null || !seenMembers.Add(app.Resource.Value + ":" + key.Value))
                    return Error.New("Shared values must reference distinct required variables, once per group.");
                members.Add(new Member(app.Resource, key));
            }
            shared.Add(LanguageExt.Prelude.Seq<Member>(members.OrderBy(m => m.Resource.Value, StringComparer.Ordinal)
                .ThenBy(m => m.Variable.Value, StringComparer.Ordinal).ToArray()));
        }
        return new OperationalConfigurationContract(input.Composition,
            LanguageExt.Prelude.Seq<ApplicationRequirements>(applications.ToArray()),
            LanguageExt.Prelude.Seq<Seq<Member>>(shared.OrderBy(g => g.First().Resource.Value + ":" + g.First().Variable.Value,
                StringComparer.Ordinal).ToArray()));
    }

    private static Fin<ApplicationRequirements> BuildApplication(CompositionApplication app,
        ApplicationConfigurationDeclaration raw, CompositionTopology topology)
    {
        if (raw.Required.IsDefault || raw.PublicValues.IsDefault || raw.Endpoints.IsDefault || raw.SqlConnections.IsDefault ||
            raw.PublicValues.Any(v => v is null) || raw.Endpoints.Any(v => v is null))
            return Error.New(app.Resource.Value + ": every configuration requirement list must be explicit.");
        var names = raw.Required.Concat(raw.PublicValues.Select(v => v.Variable)).Concat(raw.Endpoints.Select(v => v.Variable))
            .Concat(raw.SqlConnections).ToArray();
        if (names.Length > 128 || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            return Error.New(app.Resource.Value + ": duplicate or excessive configuration variable requirements.");
        var keys = new Dictionary<string, ConfigurationVariableReference>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var key = ConfigurationVariableReference.Transform(new(name));
            if (key.IsFail) return Error.New(app.Resource.Value + ": invalid variable reference.");
            keys.Add(name, key.Match(Succ: v => v, Fail: _ => throw new InvalidOperationException()));
        }
        if (raw.PublicValues.Any(v => string.IsNullOrWhiteSpace(v.Value) || v.Value.Length > 300 || v.Value.Any(char.IsControl)))
            return Error.New(app.Resource.Value + ": public values must be explicit nonempty literals.");
        if (raw.SqlConnections.Any(v => !v.StartsWith("ConnectionStrings__", StringComparison.OrdinalIgnoreCase)) ||
            (app.InfrastructureWaits.Any() && raw.SqlConnections.Length == 0))
            return Error.New(app.Resource.Value + ": external SQL dependencies require declared connection-string settings.");
        var endpoints = new List<EndpointSetting>();
        foreach (var endpoint in raw.Endpoints)
        {
            var target = topology.Applications.SingleOrDefault(a => a.Resource.Value == endpoint.Target);
            if (target is null || !app.ApplicationWaits.Any(w => w == target.Resource))
                return Error.New(app.Resource.Value + ": endpoint target must be a declared application dependency.");
            endpoints.Add(new EndpointSetting(keys[endpoint.Variable], target.Resource));
        }
        return new ApplicationRequirements(app.Resource,
            LanguageExt.Prelude.Seq<ConfigurationVariableReference>(raw.Required.OrderBy(v => v, StringComparer.Ordinal).Select(v => keys[v]).ToArray()),
            LanguageExt.Prelude.Seq<PublicSetting>(raw.PublicValues.OrderBy(v => v.Variable, StringComparer.Ordinal)
                .Select(v => new PublicSetting(keys[v.Variable], v.Value)).ToArray()),
            LanguageExt.Prelude.Seq<EndpointSetting>(endpoints.OrderBy(v => v.Variable.Value, StringComparer.Ordinal).ToArray()),
            LanguageExt.Prelude.Seq<ConfigurationVariableReference>(raw.SqlConnections.OrderBy(v => v, StringComparer.Ordinal).Select(v => keys[v]).ToArray()));
    }
}
