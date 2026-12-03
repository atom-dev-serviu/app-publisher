using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Admission is called while the storage implementation holds the same
// creation lock as initial-installation attempts. No IIS mutation occurs here.
public sealed record DifferentialAttemptAdmission : DiscreteSpace<DifferentialAttemptAdmission>,
    Transformable<DifferentialAttemptAdmission.Input, DifferentialAttemptAdmission>
{
    public readonly record struct Input(DifferentialPublicationAttempt Candidate,
        ImmutableArray<PublicationAttempt> InitialHistory,
        ImmutableArray<DifferentialPublicationAttempt> DifferentialHistory);

    private DifferentialAttemptAdmission(DifferentialPublicationAttempt candidate) => Candidate = candidate;
    public DifferentialPublicationAttempt Candidate { get; }

    public static Fin<DifferentialAttemptAdmission> Transform(Input input)
    {
        if (input.Candidate is null || input.Candidate.CurrentState.Events.Any() ||
            input.InitialHistory.IsDefault || input.DifferentialHistory.IsDefault ||
            input.InitialHistory.Any(a => a is null) || input.DifferentialHistory.Any(a => a is null))
            return Error.New("Differential admission requires a new attempt and complete prior histories.");

        var ids = input.InitialHistory.Select(x => x.CurrentState.Id)
            .Concat(input.DifferentialHistory.Select(x => x.CurrentState.Id)).ToArray();
        if (ids.Distinct().Count() != ids.Length || ids.Contains(input.Candidate.CurrentState.Id))
            return Error.New("A publication identity is already in use.");

        if (input.InitialHistory.Any(x => !x.Succeeded && !x.FilesPublished && !x.RecoveryVerified) ||
            input.DifferentialHistory.Any(x => x.Unresolved))
            return Error.New("Unresolved publication attempts prevent new differential admission.");

        var manifest = input.Candidate.CurrentState.Manifest;
        var workspace = manifest.Workspace;
        if (input.InitialHistory.Select(x => x.CurrentState.Manifest.Preparation.Workspace)
                .Any(w => w.Id == workspace.Id || w.Directory == workspace.Directory) ||
            input.DifferentialHistory.Select(x => x.CurrentState.Manifest.Workspace)
                .Any(w => w.Id == workspace.Id || w.Directory == workspace.Directory))
            return Error.New("An accepted preparation workspace cannot be reused in a new publication attempt.");

        var priorInitial = input.InitialHistory.Where(x => x.Succeeded).ToArray();
        foreach (var target in manifest.Targets)
        {
            var matching = new List<(PublicationAttempt Attempt, InstallationIdentity Identity,
                string Revision)>();
            foreach (var old in priorInitial)
            {
                var prior = old.CurrentState.Manifest;
                foreach (var binding in prior.Bindings.Bindings)
                {
                    var app = prior.Bindings.Topology.Applications.Single(a => a.Resource == binding.Resource);
                    var identity = InstallationIdentity.Transform(new(
                        prior.Preparation.Workspace.Composition, app, binding));
                    if (identity.IsFail) return Error.New("Existing journal has invalid installation identity.");
                    var previous = identity.Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());
                    if (!SharesTarget(previous, target.Identity)) continue;
                    var revision = prior.Preparation.Workspace.Composition.Participants.Single(p =>
                        app.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal));
                    matching.Add((old, previous, revision.Source.Commit.Value));
                }
            }

            if (target.Operation == DifferentialOperationKind.Conserve)
            {
                if (matching.Count == 0 || matching.Any(m => m.Identity != target.Identity ||
                    m.Revision != target.RequiredCommit || m.Attempt.CurrentState.Id != target.PriorAttempt))
                    return Error.New("A conserved target has changed or ambiguous recorded provenance.");
            }
            else if (target.Operation == DifferentialOperationKind.Install)
            {
                if (matching.Count != 0)
                    return Error.New("New installation overlaps an existing successful installation.");
            }
            else return Error.New("Differential attempt includes an unsupported operation.");
        }

        // A completed differential installation is not automatically an
        // installation source until the reader/planner explicitly supports it.
        // Deny further attempts rather than silently discard its provenance.
        if (input.DifferentialHistory.Any(x => x.Succeeded))
            return Error.New("Differential successes require explicit subsequent-history reconciliation.");

        return new DifferentialAttemptAdmission(input.Candidate);
    }

    private static bool SharesTarget(InstallationIdentity left, InstallationIdentity right) =>
        left.Destination.Equals(right.Destination, StringComparison.OrdinalIgnoreCase) ||
        left.Destination.StartsWith(right.Destination.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ||
        right.Destination.StartsWith(left.Destination.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ||
        left.Pool == right.Pool ||
        left.Site == right.Site && left.VirtualPath == right.VirtualPath;
}
