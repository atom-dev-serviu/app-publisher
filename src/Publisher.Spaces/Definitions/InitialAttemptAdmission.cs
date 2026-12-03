using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// First-cut admission, not a general multi-Composition coordination policy.
public sealed record InitialAttemptAdmission : DiscreteSpace<InitialAttemptAdmission>,
    Transformable<InitialAttemptAdmission.Input, InitialAttemptAdmission>
{
    public readonly record struct Input(PublicationAttempt Candidate, ImmutableArray<PublicationAttempt> PriorAttempts);
    private InitialAttemptAdmission(PublicationAttempt candidate) => Candidate = candidate;
    public PublicationAttempt Candidate { get; }

    public static Fin<InitialAttemptAdmission> Transform(Input input)
    {
        if (input.Candidate is null || input.Candidate.CurrentState.Events.Any() || input.PriorAttempts.IsDefault ||
            input.PriorAttempts.Any(a => a is null))
            return Error.New("A new initial attempt and the observed prior journal history are required.");
        var candidate = input.Candidate.CurrentState;
        if (input.PriorAttempts.Select(a => a.CurrentState.Id).Distinct().Count() != input.PriorAttempts.Length ||
            input.PriorAttempts.Any(a => a.CurrentState.Id == candidate.Id))
            return Error.New("Publication attempt identity conflicts with the journal.");
        if (input.PriorAttempts.Any(a => !a.Succeeded && !a.FilesPublished && !a.RecoveryVerified))
            return Error.New("An incomplete or unresolved publication attempt exists. Reconcile it before opening another.");

        var workspace = candidate.Manifest.Preparation.Workspace;
        if (input.PriorAttempts.Any(a =>
            a.CurrentState.Manifest.Preparation.Workspace.Id == workspace.Id ||
            a.CurrentState.Manifest.Preparation.Workspace.Directory.Value.Equals(workspace.Directory.Value, StringComparison.OrdinalIgnoreCase)))
            return Error.New("A new publication requires a fresh preparation workspace; prior attempts cannot be replayed.");

        var bindings = candidate.Manifest.Bindings;
        foreach (var installed in input.PriorAttempts.Where(a => a.Succeeded || a.FilesPublished).Select(a => a.CurrentState.Manifest.Bindings))
        {
            if (bindings.Profile == installed.Profile && bindings.Environment == installed.Environment)
                return Error.New("An installation is already recorded for this profile and environment; updates are outside the first cut.");
            if (bindings.Bindings.Any(a => installed.Bindings.Any(b =>
                a.Destination.ContainsOrEquals(b.Destination.Value) || b.Destination.ContainsOrEquals(a.Destination.Value) ||
                (a.Application.SiteName + a.Application.VirtualPath).Equals(b.Application.SiteName + b.Application.VirtualPath, StringComparison.OrdinalIgnoreCase) ||
                a.Pool.Value.Equals(b.Pool.Value, StringComparison.OrdinalIgnoreCase))))
                return Error.New("The candidate shares an installed IIS target; multi-Composition coordination is outside the first cut.");
        }

        // Historical evidence from this store only. Compare both annotated tag
        // object and target commit for the root and explicit participant tags.
        var observed = new Dictionary<(string Repository, string Tag), (string Object, string Commit)>();
        foreach (var state in input.PriorAttempts.Select(a => a.CurrentState).Append(candidate))
        {
            var source = state.Manifest.Preparation.Workspace.Composition;
            var tags = source.Participants.Select(p =>
                (Repository: p.Source.Repository.Value, Tag: p.Tag.Value, Object: p.TagObject.Value, Commit: p.Source.Commit.Value))
                .Append((source.Version.Repository.Value, source.Version.Tag.Value, source.Version.TagObject.Value, source.Version.TargetObject.Value));
            foreach (var (repository, tag, tagObject, commit) in tags)
            {
                var key = (repository, tag);
                var revision = (tagObject, commit);
                if (observed.TryGetValue(key, out var prior) && prior != revision)
                    return Error.New("A previously recorded tag resolves to a different object or commit.");
                observed[key] = revision;
            }
        }
        return new InitialAttemptAdmission(input.Candidate);
    }
}
