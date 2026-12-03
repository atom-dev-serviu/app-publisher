using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Resolution of a specific observation, not a promise that a remote tag cannot move.
public sealed record ResolvedPublicationTag : DiscreteSpace<ResolvedPublicationTag>,
    Transformable<ResolvedPublicationTag.Input, ResolvedPublicationTag>
{
    public readonly record struct Input(RepositoryReference Repository, PublicationTag Requested,
        ImmutableArray<RemoteTagObservation> Observed);

    private ResolvedPublicationTag(RepositoryReference repository, PublicationTag tag,
        GitObjectReference tagObject, GitObjectReference targetObject)
    {
        Repository = repository;
        Tag = tag;
        TagObject = tagObject;
        TargetObject = targetObject;
    }

    public RepositoryReference Repository { get; }
    public PublicationTag Tag { get; }
    public GitObjectReference TagObject { get; }
    // Object type must be checked during checkout; ls-remote alone does not prove it is a commit.
    public GitObjectReference TargetObject { get; }

    public static Fin<ResolvedPublicationTag> Transform(Input input)
    {
        if (input.Repository is null || input.Requested is null || input.Observed.IsDefault)
            return Error.New("Repository, requested tag and remote observations are required.");

        if (input.Observed.Any(x => string.IsNullOrEmpty(x.Name)) ||
            input.Observed.GroupBy(x => x.Name, StringComparer.Ordinal).Any(g => g.Count() != 1))
            return Error.New("Ambiguous or invalid remote tag observations.");

        var candidates = new List<(PublicationTag Tag, RemoteTagObservation Observation)>();
        foreach (var observed in input.Observed)
            PublicationTag.Transform(new(observed.Name)).Match(
                Succ: tag => { candidates.Add((tag, observed)); return true; },
                Fail: _ => false);

        var requested = candidates.Where(x => x.Tag == input.Requested).ToArray();
        if (requested.Length != 1)
            return Error.New($"Requested tag {input.Requested.Value} does not exist among eligible publication tags.");

        var latest = candidates.Max(x => x.Tag.NumericVersion)!;
        var sameCore = candidates.Where(x => x.Tag.NumericVersion == latest).ToArray();
        var highest = sameCore.Where(candidate => !sameCore.Any(other =>
            other.Tag.ComparePrecedence(candidate.Tag).Match(Some: comparison => comparison > 0, None: () => false)))
            .ToArray();
        if (highest.Length != 1)
            return Error.New("Latest version is ambiguous: " + string.Join(", ", highest.Select(x => x.Tag.Value)));
        if (highest[0].Tag != input.Requested)
            return Error.New($"Requested tag {input.Requested.Value} is outdated. Latest eligible tag: {highest[0].Tag.Value}.");

        var selected = requested[0].Observation;
        return
            from tag in GitObjectReference.Transform(new(selected.ObjectId))
            from target in GitObjectReference.Transform(new(selected.PeeledObjectId ?? selected.ObjectId))
            select new ResolvedPublicationTag(input.Repository, input.Requested, tag, target);
    }
}
