using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record ParticipantRevision : DiscreteSpace<ParticipantRevision>, Transformable<ParticipantRevision.Input, ParticipantRevision>
{
    public readonly record struct Input(SourceRevision Source, GitTagReference Tag, GitObjectReference TagObject,
        GitObjectReference TagTarget);
    private ParticipantRevision(Input input)
    {
        Source = input.Source;
        Tag = input.Tag;
        TagObject = input.TagObject;
    }
    public SourceRevision Source { get; }
    public GitTagReference Tag { get; }
    public GitObjectReference TagObject { get; }

    public static Fin<ParticipantRevision> Transform(Input input) =>
        input.Source is null || !input.Source.Direct || input.Tag is null || input.TagObject is null ||
        input.TagTarget != input.Source.Commit
            ? Error.New("Participant tag must resolve exactly to its direct pinned gitlink commit.")
            : new ParticipantRevision(input);
}
