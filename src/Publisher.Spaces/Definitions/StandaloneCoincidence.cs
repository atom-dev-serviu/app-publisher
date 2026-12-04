using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public enum StandaloneCoincidenceKind
{
    CreationCandidate,
    ExistingInstallationCandidate,
    MissingIisSite,
    MissingDeploymentDirectory,
    FalseCoincidence
}

// Pure classification: never adopts an existing installation on names alone.
public sealed record StandaloneCoincidence : DiscreteSpace<StandaloneCoincidence>,
    Transformable<StandaloneCoincidence.Input, StandaloneCoincidence>
{
    public readonly record struct Input(StandaloneInstallationPlan Plan, StandaloneIisObservation Observation);
    public sealed record Item(StandaloneInstallationPlan.Target Target, StandaloneCoincidenceKind Kind, string Diagnostic);

    private StandaloneCoincidence(StandaloneInstallationPlan plan, Seq<Item> items)
    {
        Plan = plan;
        Items = items;
    }

    public StandaloneInstallationPlan Plan { get; }
    public Seq<Item> Items { get; }
    public bool AllCreation => Items.All(x => x.Kind == StandaloneCoincidenceKind.CreationCandidate);

    public static Fin<StandaloneCoincidence> Transform(Input input)
    {
        if (input.Plan is null || input.Observation is null || input.Observation.Targets.IsDefault ||
            input.Observation.Targets.Any(t => t is null) || !input.Observation.IisAvailable ||
            input.Observation.Targets.Length != input.Plan.Targets.Count() ||
            input.Observation.Targets.Select(t => t.SiteName).Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
                input.Observation.Targets.Length ||
            !input.Plan.Targets.Select(t => t.SiteName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(input.Observation.Targets.Select(t => t.SiteName)))
            return Error.New("Standalone IIS observation must cover exactly the verified target set.");

        return new StandaloneCoincidence(input.Plan, LanguageExt.Prelude.Seq<Item>(
            input.Plan.Targets.Select(target => Classify(input.Plan, target, input.Observation.Targets.Single(t =>
                t.SiteName.Equals(target.SiteName, StringComparison.OrdinalIgnoreCase)))).ToArray()));
    }

    public static Item Classify(StandaloneInstallationPlan plan, StandaloneInstallationPlan.Target target,
        StandaloneTargetObservation observed)
    {
        if (observed.SiteExists && !observed.DirectoryExists)
            return new(target, StandaloneCoincidenceKind.MissingDeploymentDirectory,
                "IIS site exists, but the expected deployment directory is absent.");
        if (!observed.SiteExists && observed.DirectoryExists)
            return new(target, StandaloneCoincidenceKind.MissingIisSite,
                "Deployment directory exists, but the expected IIS site is absent.");
        if (!observed.SiteExists && !observed.DirectoryExists)
            return observed.PoolNameConflict || !observed.PortAvailable || observed.Linked
                ? new(target, StandaloneCoincidenceKind.FalseCoincidence,
                    "New target conflicts with an existing pool, listener or linked path.")
                : new(target, StandaloneCoincidenceKind.CreationCandidate,
                    "Neither IIS site nor deployment directory exists; preflight remains required.");

        if (observed.Linked || observed.IisPhysicalPath is null ||
            !observed.IisPhysicalPath.Equals(target.Destination.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(observed.IisPool, target.Pool.Value, StringComparison.OrdinalIgnoreCase) ||
            !observed.DedicatedPool || !observed.NoForeignApplications || !observed.BindingMatches ||
            !observed.PoolConfigurationMatches || !observed.SiteAutoStart || !observed.PoolAutoStart)
            return new(target, StandaloneCoincidenceKind.FalseCoincidence,
                "IIS path, pool, virtual applications or bindings conflict with the expected target.");
        if (observed.InstalledVersion is null || observed.ManifestError is not null ||
            observed.InstalledVersion.SchemaVersion != 1 || !observed.InstalledVersion.InstallationVerified)
            return new(target, StandaloneCoincidenceKind.FalseCoincidence,
                "Installed version manifest is absent, invalid or has an unknown schema.");
        var manifest = observed.InstalledVersion;
        if (manifest.AttemptId is null || manifest.AttemptId.Length != 32 ||
            !manifest.AttemptId.All(Uri.IsHexDigit))
            return new(target, StandaloneCoincidenceKind.FalseCoincidence,
                "Installed manifest is missing its verified durable attempt identity.");
        if (!manifest.Repository.Equals(target.Owner.Source.Repository.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.Commit, target.Owner.Source.Commit.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.Version, target.Owner.Tag.Value, StringComparison.Ordinal) ||
            !manifest.Composition.Equals(plan.Composition.Version.Repository.Value, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.CompositionTag, plan.Composition.Version.Tag.Value, StringComparison.Ordinal))
            return new(target, StandaloneCoincidenceKind.FalseCoincidence,
                "Installed manifest provenance differs from the requested pinned Composition and participant.");
        return new(target, StandaloneCoincidenceKind.ExistingInstallationCandidate,
            "Existing pinned installation recognized; updates remain unsupported.");
    }
}
