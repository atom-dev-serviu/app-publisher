using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PublicationEventKind : MaintainedSpace<PublicationEventKind>, Transformable<PublicationEventKind.Input, PublicationEventKind>
{
    public readonly record struct Input(string Value);
    private PublicationEventKind(string value) => Value = value;
    public string Value { get; }
    public static PublicationEventKind CopyStarted { get; } = new("CopyStarted");
    public static PublicationEventKind CopyVerified { get; } = new("CopyVerified");
    public static PublicationEventKind ConfigurationHandoffStarted { get; } = new("ConfigurationHandoffStarted");
    public static PublicationEventKind ConfigurationConfirmed { get; } = new("ConfigurationConfirmed");
    public static PublicationEventKind StartRequested { get; } = new("StartRequested");
    public static PublicationEventKind HealthVerified { get; } = new("HealthVerified");
    public static PublicationEventKind WorkspaceCleanupStarted { get; } = new("WorkspaceCleanupStarted");
    public static PublicationEventKind WorkspaceCleanupVerified { get; } = new("WorkspaceCleanupVerified");
    public static PublicationEventKind WorkspaceCleanupWarning { get; } = new("WorkspaceCleanupWarning");
    public static PublicationEventKind FilesPublished { get; } = new("FilesPublished");
    public static PublicationEventKind Succeeded { get; } = new("Succeeded");
    public static PublicationEventKind FailedBeforeStartup { get; } = new("FailedBeforeStartup");
    public static PublicationEventKind CancelledBeforeStartup { get; } = new("CancelledBeforeStartup");
    public static PublicationEventKind RecoveryStarted { get; } = new("RecoveryStarted");
    public static PublicationEventKind RecoveryVerified { get; } = new("RecoveryVerified");
    public static PublicationEventKind ConservedReverified { get; } = new("ConservedReverified");
    public static PublicationEventKind InterventionRequired { get; } = new("InterventionRequired");

    public static Seq<PublicationEventKind> All => LanguageExt.Prelude.Seq<PublicationEventKind>(
        CopyStarted, CopyVerified, ConfigurationHandoffStarted, ConfigurationConfirmed, StartRequested, HealthVerified, WorkspaceCleanupStarted, WorkspaceCleanupVerified, WorkspaceCleanupWarning, FilesPublished, Succeeded, FailedBeforeStartup, CancelledBeforeStartup, RecoveryStarted, RecoveryVerified, ConservedReverified, InterventionRequired);

    public static Fin<PublicationEventKind> Transform(Input input) =>
        All.FirstOrDefault(k => k.Value == input.Value) is { } kind
            ? Fin.Succ(kind) : Fin.Fail<PublicationEventKind>(Error.New("Unknown publication journal event."));
}
