using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Events carry no arbitrary diagnostic text, credentials or SQL connection strings.
public sealed record PublicationEvent : DiscreteSpace<PublicationEvent>, Transformable<PublicationEvent.Input, PublicationEvent>
{
    public readonly record struct Input(PublicationEventKind Kind, Option<ApplicationResourceReference> Resource, DateTimeOffset ObservedAt);
    private PublicationEvent(Input input)
    {
        Kind = input.Kind;
        Resource = input.Resource;
        ObservedAt = input.ObservedAt;
    }
    public PublicationEventKind Kind { get; }
    public Option<ApplicationResourceReference> Resource { get; }
    public DateTimeOffset ObservedAt { get; }

    public static Fin<PublicationEvent> Transform(Input input)
    {
        if (input.Kind is null || input.ObservedAt == default)
            return Error.New("Publication event requires a recognized kind and observation time.");
        bool perApplication = input.Kind == PublicationEventKind.CopyStarted || input.Kind == PublicationEventKind.CopyVerified ||
            input.Kind == PublicationEventKind.StartRequested || input.Kind == PublicationEventKind.HealthVerified;
        if (input.Resource.IsSome != perApplication)
            return Error.New("Publication event resource does not match its kind.");
        return new PublicationEvent(input);
    }
}
