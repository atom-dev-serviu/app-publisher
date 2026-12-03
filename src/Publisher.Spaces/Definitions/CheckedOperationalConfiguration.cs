using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Snapshot of checked declared pool settings and SQL target evidence. No secret
// values or their hashes enter this Space. It does not certify arbitrary app code.
public sealed record CheckedOperationalConfiguration : DiscreteSpace<CheckedOperationalConfiguration>,
    Transformable<CheckedOperationalConfiguration.Input, CheckedOperationalConfiguration>
{
    public readonly record struct Input(StagedInitialInstallation Stage, OperationalConfigurationContract Contract,
        OperationalConfigurationObservation Observation);
    private CheckedOperationalConfiguration(Input input)
    {
        Stage = input.Stage;
        Contract = input.Contract;
    }
    public StagedInitialInstallation Stage { get; }
    public OperationalConfigurationContract Contract { get; }

    public static Fin<CheckedOperationalConfiguration> Transform(Input input)
    {
        if (input.Stage is null || input.Contract is null || input.Observation is null ||
            input.Contract.Composition != input.Stage.Plan.Composition ||
            input.Observation.WorkspaceId != input.Stage.Preparation.Workspace.Id.Value ||
            input.Observation.RootCommit != input.Contract.Composition.Version.TargetObject.Value ||
            input.Observation.Applications.IsDefault)
            return Error.New("Configuration evidence is not bound to the staged version and workspace.");
        var observed = input.Observation.Applications;
        var expected = input.Contract.Applications.Select(a => a.Resource.Value).ToHashSet(StringComparer.Ordinal);
        if (observed.Any(a => a is null) || observed.Select(a => a.Resource).Distinct(StringComparer.Ordinal).Count() != observed.Length ||
            !expected.SetEquals(observed.Select(a => a.Resource)))
            return Error.New("Configuration observation must cover every application exactly once.");
        var errors = new List<string>();
        foreach (var app in observed)
        {
            if (!app.RequiredValuesPresent) errors.Add(app.Resource + ": missing required pool settings.");
            if (!app.PublicValuesMatch) errors.Add(app.Resource + ": public configuration values differ from the source contract.");
            if (!app.EndpointsMatch) errors.Add(app.Resource + ": service endpoints differ from the authorized profile.");
            if (!app.NoArtifactOverrides) errors.Add(app.Resource + ": the artifact can override declared pool settings.");
        }
        if (!input.Observation.SharedValuesMatch) errors.Add("Shared configuration requirements do not match.");
        if (input.Observation.SqlConnectionsChecked != input.Contract.SqlConnectionCount ||
            input.Observation.InitialSharedDatabaseVerified != (input.Contract.SqlConnectionCount > 0))
            errors.Add("Declared SQL connections and the shared initial database were not verified.");
        return errors.Count == 0 ? Fin.Succ(new CheckedOperationalConfiguration(input))
            : Fin.Fail<CheckedOperationalConfiguration>(Error.New(string.Join(Environment.NewLine, errors)));
    }
}
