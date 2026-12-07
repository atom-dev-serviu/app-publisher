using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Standalone installation decisions are derived from verified IIS/journal
// provenance, not from legacy profile or first-cut publication history.
public sealed record StandaloneDifferentialCandidate : DiscreteSpace<StandaloneDifferentialCandidate>,
    Transformable<StandaloneDifferentialCandidate.Input, StandaloneDifferentialCandidate>
{
    public readonly record struct Input(StandaloneInstallationPlan Plan, StandaloneIisObservation Observation);
    public sealed record Decision(StandaloneInstallationPlan.Target Target, DifferentialOperationKind Operation,
        string Explanation);

    private StandaloneDifferentialCandidate(StandaloneInstallationPlan plan, Seq<Decision> decisions)
    {
        Plan = plan;
        Decisions = decisions;
    }

    public StandaloneInstallationPlan Plan { get; }
    public Seq<Decision> Decisions { get; }
    public bool HasBlocks => Decisions.Any(d => d.Operation == DifferentialOperationKind.Block);
    public bool RequiresChanges => Decisions.Any(d => d.Operation == DifferentialOperationKind.Install);
    public bool AllCreation => Decisions.All(d => d.Operation == DifferentialOperationKind.Install);
    public bool AllConserved => Decisions.All(d => d.Operation == DifferentialOperationKind.Conserve);
    public Seq<StandaloneInstallationPlan.Target> Selected =>
        LanguageExt.Prelude.Seq<StandaloneInstallationPlan.Target>(Decisions
            .Where(d => d.Operation == DifferentialOperationKind.Install).Select(d => d.Target).ToArray());
    public Seq<StandaloneInstallationPlan.Target> Conserved =>
        LanguageExt.Prelude.Seq<StandaloneInstallationPlan.Target>(Decisions
            .Where(d => d.Operation == DifferentialOperationKind.Conserve).Select(d => d.Target).ToArray());

    // Discovery is allowed to report actual ports belonging to prior *verified*
    // Standalone installs. Reconciliation preserves those exact bindings and
    // uses the first free candidate port for any new Hosting.
    public static Fin<StandaloneInstallationPlan> ReconcilePorts(StandaloneInstallationPlan initial,
        StandaloneIisObservation discovery)
    {
        if (!Covers(initial, discovery))
            return Error.New("Standalone port reconciliation requires complete independent target observation.");
        var existing = ImmutableArray.CreateBuilder<StandaloneInstallationPlan.PortOverride>();
        foreach (var target in initial.Targets)
        {
            var observed = discovery.Targets.Single(t => t.SiteName.Equals(target.SiteName,
                StringComparison.OrdinalIgnoreCase));
            if (observed.SiteExists && observed.DirectoryExists && HasMatchingProvenance(target, observed) &&
                observed.ObservedPort is >= 1024 and <= 65535 &&
                observed.ObservedScheme == new Uri(target.Address.Value).Scheme &&
                ValidDedicatedSite(target, observed, requireBinding: false))
                existing.Add(new(target.SiteName, observed.ObservedPort.Value));
        }
        return StandaloneInstallationPlan.Transform(new(initial.Composition, initial.Environment,
            initial.Root, initial.FirstPort, initial.HttpsCertificate, existing.ToImmutable()));
    }

    public static Fin<StandaloneDifferentialCandidate> Transform(Input input)
    {
        if (!Covers(input.Plan, input.Observation))
            return Error.New("Differential Standalone planning requires exact, unambiguous IIS observation.");
        return new StandaloneDifferentialCandidate(input.Plan,
            LanguageExt.Prelude.Seq<Decision>(input.Plan.Targets.Select(target =>
            {
                var observed = input.Observation.Targets.Single(t =>
                    t.SiteName.Equals(target.SiteName, StringComparison.OrdinalIgnoreCase));
                if (!observed.SiteExists && !observed.DirectoryExists)
                    return new Decision(target,
                        !observed.PoolNameConflict && observed.PortAvailable && !observed.Linked
                            ? DifferentialOperationKind.Install : DifferentialOperationKind.Block,
                        "New target requires an unoccupied dedicated IIS site, pool, path and loopback port.");
                if (observed.SiteExists && observed.DirectoryExists &&
                    ValidDedicatedSite(target, observed, requireBinding: true) &&
                    HasMatchingProvenance(target, observed))
                    return new Decision(target, DifferentialOperationKind.Conserve,
                        "Same pinned participant and verified successful origin journal; preserve installed files, IIS binding and running worker.");
                return new Decision(target, DifferentialOperationKind.Block,
                    "Existing installation or partial target does not match authorized standalone identity, pinned commit, IIS state or verified origin journal.");
            }).ToArray()));
    }

    private static bool Covers(StandaloneInstallationPlan plan, StandaloneIisObservation observation) =>
        plan is not null && observation is not null && observation.IisAvailable &&
        !observation.Targets.IsDefault && observation.Targets.All(t => t is not null) &&
        observation.Targets.Length == plan.Targets.Count() &&
        observation.Targets.Select(t => t.SiteName).Distinct(StringComparer.OrdinalIgnoreCase).Count() ==
            observation.Targets.Length &&
        plan.Targets.Select(t => t.SiteName).ToHashSet(StringComparer.OrdinalIgnoreCase)
            .SetEquals(observation.Targets.Select(t => t.SiteName));

    private static bool ValidDedicatedSite(StandaloneInstallationPlan.Target target,
        StandaloneTargetObservation actual, bool requireBinding)
    {
        var address = new Uri(target.Address.Value);
        return !actual.Linked &&
            actual.IisPhysicalPath?.Equals(target.Destination.Value, StringComparison.OrdinalIgnoreCase) == true &&
            string.Equals(actual.IisPool, target.Pool.Value, StringComparison.OrdinalIgnoreCase) &&
            actual.DedicatedPool && actual.NoForeignApplications &&
            actual.PoolConfigurationMatches && actual.SiteAutoStart && actual.PoolAutoStart &&
            actual.SiteStarted && actual.PoolStarted &&
            (!requireBinding || (actual.BindingMatches &&
                actual.ObservedPort == address.Port && actual.ObservedScheme == address.Scheme));
    }

    private static bool HasMatchingProvenance(StandaloneInstallationPlan.Target target,
        StandaloneTargetObservation actual)
    {
        var manifest = actual.InstalledVersion;
        return manifest is not null && actual.ManifestError is null &&
            manifest.SchemaVersion == 1 && manifest.InstallationVerified &&
            manifest.AttemptId is { Length: 32 } && manifest.AttemptId.All(Uri.IsHexDigit) &&
            manifest.Repository.Equals(target.Owner.Source.Repository.Value, StringComparison.OrdinalIgnoreCase) &&
            manifest.Commit.Equals(target.Owner.Source.Commit.Value, StringComparison.OrdinalIgnoreCase) &&
            manifest.Version.Equals(target.Owner.Tag.Value, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(manifest.Composition) &&
            !string.IsNullOrWhiteSpace(manifest.CompositionTag);
        // The original Composition and tag need not equal this requested
        // Composition: their authority was verified against the original
        // Succeeded journal by ObserveStandaloneIis.ps1.
    }
}
