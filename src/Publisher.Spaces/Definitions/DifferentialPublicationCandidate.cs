using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record DifferentialOperationKind : MaintainedSpace<DifferentialOperationKind>,
    Transformable<DifferentialOperationKind.Input, DifferentialOperationKind>
{
    public readonly record struct Input(string Value);
    private DifferentialOperationKind(string value) => Value = value;
    public string Value { get; }
    public static DifferentialOperationKind Install { get; } = new("Install");
    public static DifferentialOperationKind Conserve { get; } = new("Conserve");
    public static DifferentialOperationKind Update { get; } = new("Update");
    public static DifferentialOperationKind Block { get; } = new("Block");
    public static Seq<DifferentialOperationKind> All =>
        LanguageExt.Prelude.Seq<DifferentialOperationKind>(Install, Conserve, Update, Block);
    public static Fin<DifferentialOperationKind> Transform(Input input) =>
        All.FirstOrDefault(x => x.Value == input.Value) is { } kind
            ? Fin.Succ(kind) : Fin.Fail<DifferentialOperationKind>(Error.New("Unknown differential operation."));
}

// A candidate describes observed evidence and decisions, not permission to execute.
// The earlier publication's Composition membership is not installation identity.
public sealed record DifferentialPublicationCandidate : DiscreteSpace<DifferentialPublicationCandidate>,
    Transformable<DifferentialPublicationCandidate.Input, DifferentialPublicationCandidate>
{
    public readonly record struct Input(VersionedComposition Objective,
        DeploymentBindingSet Bindings, ImmutableArray<PublicationAttempt> History,
        IisEnvironmentObservation Iis, ImmutableArray<ObservedInstalledApplication> Observed,
        ImmutableArray<ReviewedUpgradeEvidence> ReviewedUpgrades = default);

    public sealed record Decision(CompositionApplication Application, InstallationIdentity Identity,
        DeploymentBinding Binding, DifferentialOperationKind Operation, string Explanation,
        PublicationAttemptId? PriorAttempt, string? PriorCommit, string RequiredCommit);

    private DifferentialPublicationCandidate(Input input, Seq<Decision> decisions)
    {
        Objective = input.Objective;
        Bindings = input.Bindings;
        Decisions = decisions;
    }

    public VersionedComposition Objective { get; }
    public DeploymentBindingSet Bindings { get; }
    public Seq<Decision> Decisions { get; }
    public bool HasBlocks => Decisions.Any(d => d.Operation == DifferentialOperationKind.Block);
    public bool RequiresChanges => Decisions.Any(d => d.Operation is not null &&
        (d.Operation == DifferentialOperationKind.Install || d.Operation == DifferentialOperationKind.Update));

    public static Fin<DifferentialPublicationCandidate> Transform(Input input)
    {
        if (input.Objective is null || input.Bindings is null || input.Iis is null ||
            input.History.IsDefault || input.Observed.IsDefault ||
            input.History.Any(a => a is null) || input.Observed.Any(a => a is null) ||
            input.Objective.Topology != input.Bindings.Topology ||
            input.Iis.Targets.IsDefault || input.Iis.VirtualDirectories.IsDefault ||
            input.Observed.GroupBy(a => a.Resource, StringComparer.Ordinal).Any(g => g.Count() != 1))
            return Error.New("Differential planning requires complete, non-ambiguous objective, journal and observation evidence.");

        var upgrades = input.ReviewedUpgrades.IsDefault
            ? ImmutableArray<ReviewedUpgradeEvidence>.Empty : input.ReviewedUpgrades;
        if (upgrades.Any(x => x is null) ||
            upgrades.GroupBy(x => x.Resource, StringComparer.Ordinal).Any(g => g.Count() != 1))
            return Error.New("Reviewed upgrade evidence must be unambiguous.");

        var accepted = new List<Decision>();
        foreach (var resource in input.Objective.Topology.StartupOrder)
        {
            var app = input.Objective.Topology.Applications.Single(a => a.Resource == resource);
            var binding = input.Bindings.Bindings.Single(b => b.Resource == resource);
            var identity = InstallationIdentity.Transform(new(input.Objective, app, binding));
            if (identity.IsFail) return Fin.Fail<DifferentialPublicationCandidate>(
                Error.New("Unable to establish installation identity for " + resource.Value));
            var key = identity.Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());

            var required = input.Objective.Participants.Single(p =>
                app.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal));
            Decision Decide(DifferentialOperationKind operation, string explanation,
                PublicationAttemptId? id = null, string? priorCommit = null) =>
                new(app, key, binding, operation, explanation, id, priorCommit, required.Source.Commit.Value);

            var target = input.Iis.Targets.Where(t => t.Resource == resource.Value).ToArray();
            if (!input.Iis.DotnetSdkAvailable || target.Length != 1 ||
                !ValidIisTarget(binding, target[0], input.Iis.VirtualDirectories))
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "Missing, linked, shared or inconsistent authorized IIS target/SDK observation."));
                continue;
            }

            var entries = new List<(PublicationAttempt Attempt, InstallationIdentity Identity,
                ParticipantRevision Revision, PreparedApplication Artifact)>();
            bool unrecognizedOverlap = false, unresolvedOverlap = false;
            foreach (var attempt in input.History)
            {
                var state = attempt.CurrentState;
                foreach (var oldBinding in state.Manifest.Bindings.Bindings)
                {
                    var oldApp = state.Manifest.Bindings.Topology.Applications.Single(a => a.Resource == oldBinding.Resource);
                    var oldIdentity = InstallationIdentity.Transform(new(
                        state.Manifest.Preparation.Workspace.Composition, oldApp, oldBinding));
                    if (oldIdentity.IsFail) return Error.New("Journal contains installation identity that cannot be reconstructed.");
                    var previous = oldIdentity.Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());
                    if (previous.Environment != key.Environment || !key.SharesOperationalTarget(previous))
                        continue;
                    if (previous != key) { unrecognizedOverlap = true; continue; }
                    if (!attempt.Succeeded && !attempt.FilesPublished)
                    {
                        if (!attempt.RecoveryVerified) unresolvedOverlap = true;
                        continue;
                    }
                    var previousComposition = state.Manifest.Preparation.Workspace.Composition;
                    var previousRevision = previousComposition.Participants.Single(p =>
                        oldApp.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal));
                    var artifact = state.Manifest.Preparation.Applications.Single(a => a.Application.Resource == oldApp.Resource);
                    entries.Add((attempt, previous, previousRevision, artifact));
                }
            }

            if (unrecognizedOverlap || unresolvedOverlap || entries.Any(e => e.Attempt.FilesPublished))
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "Overlapping installation, unresolved attempt or manual files lack reliable installation provenance."));
                continue;
            }
            if (entries.Count == 0)
            {
                // An empty unowned destination is the only admissible first install.
                // Any contradictory installed-file observation is a blocker.
                if (input.Observed.Any(o => o.Resource == resource.Value))
                {
                    accepted.Add(Decide(DifferentialOperationKind.Block,
                        "Unrecognized installed-file observation at a destination without publication evidence."));
                    continue;
                }
                accepted.Add(target[0].DirectoryEmpty
                    ? Decide(DifferentialOperationKind.Install, "Empty authorized destination without recorded installation.")
                    : Decide(DifferentialOperationKind.Block, "Nonempty destination has no successful Publisher installation evidence."));
                continue;
            }

            var latest = entries.OrderByDescending(x => x.Attempt.CurrentState.OpenedAt).First();
            var oldCommit = latest.Revision.Source.Commit.Value;
            var oldId = latest.Attempt.CurrentState.Id;
            if (entries.Any(e => e.Revision.Source.Commit.Value != oldCommit))
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "Installed history contains incompatible revisions of the same physical installation.", oldId, oldCommit));
                continue;
            }
            var observed = input.Observed.Where(o => o.Resource == resource.Value).ToArray();
            if (target[0].DirectoryEmpty || observed.Length != 1 ||
                !observed[0].Healthy || !observed[0].OperationalConfigurationPresent ||
                observed[0].UnexpectedEntriesPresent ||
                !IntegrityMatches(latest.Artifact.Manifest, input.Bindings.Environment, observed[0].ManagedFiles))
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "Recorded artifact integrity, filesystem entries, operational configuration or live health is unverified.", oldId, oldCommit));
                continue;
            }
            if (latest.Revision.Tag.Value == required.Tag.Value &&
                (latest.Revision.TagObject.Value != required.TagObject.Value || oldCommit != required.Source.Commit.Value))
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "A previously recorded participant tag resolves to different Git objects.", oldId, oldCommit));
                continue;
            }
            if (oldCommit == required.Source.Commit.Value)
            {
                accepted.Add(Decide(DifferentialOperationKind.Conserve,
                    "Verified installation already contains the exact required participant commit; no build/copy/restart.", oldId, oldCommit));
                continue;
            }
            var priorVersion = PublicationTag.Transform(new(latest.Revision.Tag.Value));
            var nextVersion = PublicationTag.Transform(new(required.Tag.Value));
            if (priorVersion.IsFail || nextVersion.IsFail)
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    "Participant tag version order is unknown; a Git commit SHA cannot establish upgrade order.",
                    oldId, oldCommit));
                continue;
            }
            var previousNumeric = priorVersion.Match(Succ: v => v.NumericVersion,
                Fail: _ => throw new InvalidOperationException());
            var requiredNumeric = nextVersion.Match(Succ: v => v.NumericVersion,
                Fail: _ => throw new InvalidOperationException());
            int comparison = requiredNumeric.CompareTo(previousNumeric);
            if (comparison <= 0)
            {
                accepted.Add(Decide(DifferentialOperationKind.Block,
                    comparison < 0 ? "Potential downgrade; automatic downgrade is forbidden."
                        : "Equal participant version resolves to a different commit.", oldId, oldCommit));
                continue;
            }
            var reviewed = upgrades.SingleOrDefault(x => x.Resource == resource.Value &&
                x.FromCommit == oldCommit && x.ToCommit == required.Source.Commit.Value);
            accepted.Add(reviewed is { MigrationAdmissible: true, PriorCompositionRequirementsPreserved: true }
                ? Decide(DifferentialOperationKind.Update,
                    "Forward revision with explicit migration and prior-Composition compatibility evidence.", oldId, oldCommit)
                : Decide(DifferentialOperationKind.Block,
                    "A higher tag alone does not establish an admissible upgrade or preserve previous Composition requirements.",
                    oldId, oldCommit));
        }

        // Never allow different planned participants to claim the same deployment target.
        foreach (var a in accepted)
            if (accepted.Any(b => b != a && a.Identity.SharesOperationalTarget(b.Identity)))
                return Error.New("Differential objective has overlapping IIS destinations or shared pools.");

        return new DifferentialPublicationCandidate(input,
            LanguageExt.Prelude.Seq<Decision>(accepted.ToArray()));
    }

    private static bool ValidIisTarget(DeploymentBinding binding, IisTargetObservation target,
        ImmutableArray<IisVirtualDirectoryObservation> directories)
    {
        var expected = binding.Application.SiteName + binding.Application.VirtualPath;
        var root = expected.EndsWith('/') ? expected : expected + "/";
        return target.AppName.Equals(expected, StringComparison.OrdinalIgnoreCase) &&
            target.RootVdirName.Equals(root, StringComparison.OrdinalIgnoreCase) &&
            target.PhysicalPath.Equals(binding.Destination.Value, StringComparison.OrdinalIgnoreCase) &&
            target.ApplicationPool.Equals(binding.Pool.Value, StringComparison.OrdinalIgnoreCase) &&
            target.DirectoryExists && !target.Linked && target.FreeBytes > 0 &&
            !target.PoolMembers.IsDefault && target.PoolMembers.Length == 1 &&
            target.PoolMembers[0].Equals(expected, StringComparison.OrdinalIgnoreCase) &&
            directories.Count(v => v.Name.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                v.PhysicalPath.Equals(binding.Destination.Value, StringComparison.OrdinalIgnoreCase)) == 1 &&
            !directories.Any(v => !v.Name.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                v.PhysicalPath.Equals(binding.Destination.Value, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IntegrityMatches(ArtifactManifest manifest, DeploymentEnvironment environment,
        ImmutableArray<ArtifactFileObservation> files)
    {
        if (files.IsDefault || files.Any(f => f is null) ||
            files.GroupBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1))
            return false;
        // appsettings.* are operator-managed. Presence is observed separately,
        // their mutable values are not compared to the original null-only template.
        foreach (var expected in manifest.Files.Where(f => !IsOperationalConfiguration(f.RelativePath)))
        {
            var actual = files.SingleOrDefault(f =>
                f.RelativePath.Equals(expected.RelativePath, StringComparison.OrdinalIgnoreCase));
            if (actual is null || actual.Length != expected.Length ||
                !actual.Sha256.Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public static bool IsOperationalConfiguration(string relativePath) =>
        relativePath.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) ||
        (relativePath.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) &&
            relativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            !relativePath.Contains('/'));
}
