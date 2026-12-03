using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record VersionedComposition : DiscreteSpace<VersionedComposition>, Transformable<VersionedComposition.Input, VersionedComposition>
{
    public readonly record struct Input(ResolvedPublicationTag Version, VerifiedCompositionObservation Observation);
    private VersionedComposition(ResolvedPublicationTag version, CompositionTopology topology,
        Seq<SourceRevision> sources, Seq<ParticipantRevision> participants)
    {
        Version = version;
        Topology = topology;
        Sources = sources;
        Participants = participants;
    }
    public ResolvedPublicationTag Version { get; }
    public CompositionTopology Topology { get; }
    public Seq<SourceRevision> Sources { get; }
    public Seq<ParticipantRevision> Participants { get; }

    public static Fin<VersionedComposition> Transform(Input input)
    {
        if (input.Version is null || input.Observation is null || input.Observation.Gitlinks.IsDefault || input.Observation.ParticipantTags.IsDefault ||
            input.Version.TagObject.Value != input.Observation.RootTagObject ||
            input.Version.TargetObject.Value != input.Observation.RootCommit)
            return Error.New("Root checkout no longer corresponds to the resolved tag.");
        return from topology in CompositionTopology.Transform(new(input.Observation.Topology))
               from sources in ParseSources(input.Observation.Gitlinks)
               from participants in ParseParticipants(input.Observation.ParticipantTags, sources, topology)
               select new VersionedComposition(input.Version, topology, sources, participants);
    }

    private static Fin<Seq<SourceRevision>> ParseSources(IEnumerable<GitlinkObservation> raw)
    {
        var result = new List<SourceRevision>();
        var errors = new List<string>();
        foreach (var item in raw)
        {
            var source = from path in RepositoryRelativePath.Transform(new(item.Path))
                         from repository in RepositoryReference.Transform(new(item.Repository))
                         from expected in GitObjectReference.Transform(new(item.ExpectedCommit))
                         from actual in GitObjectReference.Transform(new(item.CheckedOutCommit))
                         from accepted in SourceRevision.Transform(new(repository, path, expected, actual, item.Direct))
                         select accepted;
            source.Match(Succ: v => { result.Add(v); return true; }, Fail: e => { errors.Add(e.ToString()); return false; });
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        if (result.Select(x => x.Path.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Count)
            return Error.New("Ambiguous gitlink path.");
        return LanguageExt.Prelude.Seq<SourceRevision>(result.OrderBy(x => x.Path.Value, StringComparer.Ordinal).ToArray());
    }

    private static Fin<Seq<ParticipantRevision>> ParseParticipants(IEnumerable<ParticipantTagObservation> raw,
        Seq<SourceRevision> sources, CompositionTopology topology)
    {
        var direct = sources.Where(x => x.Direct).ToArray();
        var required = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var app in topology.Applications)
        {
            var owners = direct.Where(x => app.Project.Value.StartsWith(x.Path.Value + "/", StringComparison.Ordinal)).ToArray();
            if (owners.Length != 1) return Error.New("Each application project must belong to exactly one direct participant gitlink.");
            required.Add(owners[0].Path.Value);
        }
        var declarations = raw.ToArray();
        if (declarations.Select(x => x.Path).Distinct(StringComparer.Ordinal).Count() != declarations.Length ||
            !required.SetEquals(declarations.Select(x => x.Path)))
            return Error.New("Participant tag declarations must exactly cover the discovered application-owning gitlinks.");
        var result = new List<ParticipantRevision>();
        var errors = new List<string>();
        foreach (var declaration in declarations)
        {
            var source = direct.Single(x => x.Path.Value == declaration.Path);
            var participant = from tag in GitTagReference.Transform(new(declaration.Tag))
                              from tagObject in GitObjectReference.Transform(new(declaration.TagObject))
                              from target in GitObjectReference.Transform(new(declaration.TagTarget))
                              from accepted in ParticipantRevision.Transform(new(source, tag, tagObject, target))
                              select accepted;
            participant.Match(Succ: v => { result.Add(v); return true; }, Fail: e => { errors.Add($"{declaration.Path}: {e}"); return false; });
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        return LanguageExt.Prelude.Seq<ParticipantRevision>(result.OrderBy(x => x.Source.Path.Value, StringComparer.Ordinal).ToArray());
    }
}
