using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PublicationAttemptId : DiscreteSpace<PublicationAttemptId>, Transformable<PublicationAttemptId.Input, PublicationAttemptId>
{
    public readonly record struct Input(Guid Value);
    private PublicationAttemptId(Guid value) => Value = value;
    public Guid Value { get; }
    public static Fin<PublicationAttemptId> Transform(Input input) =>
        input.Value == Guid.Empty ? Fin.Fail<PublicationAttemptId>(Error.New("Publication attempt identity is required."))
            : Fin.Succ(new PublicationAttemptId(input.Value));
}
