using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A stable attempt identity with immutable, append-only accepted snapshots.
// Equality includes the whole history, not only identity.
public sealed record PublicationAttempt : DiscreteSpace<PublicationAttempt>,
    Transformable<PublicationAttempt.Input, PublicationAttempt>, Evolvable<PublicationAttempt, PublicationAttempt.State>
{
    public readonly record struct Input(PublicationAttemptId Id, PublicationAttemptManifest Manifest,
        DateTimeOffset OpenedAt, ImmutableArray<PublicationEvent> Events);

    public sealed record State
    {
        private State(PublicationAttemptId id, PublicationAttemptManifest manifest, DateTimeOffset openedAt, Seq<PublicationEvent> events)
        {
            Id = id;
            Manifest = manifest;
            OpenedAt = openedAt;
            Events = events;
        }

        public PublicationAttemptId Id { get; }
        public PublicationAttemptManifest Manifest { get; }
        public DateTimeOffset OpenedAt { get; }
        public Seq<PublicationEvent> Events { get; init; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern State NewState(PublicationAttemptId id, PublicationAttemptManifest manifest, DateTimeOffset openedAt, Seq<PublicationEvent> events);

    private PublicationAttempt(State state) => CurrentState = state;
    public State CurrentState { get; }
    public string LastRecordedPhase => CurrentState.Events.LastOrDefault()?.Kind.Value ?? "Opened";
    // A durable intent before startup marks the uncertainty boundary, even
    // if a process crashes before observing any SQL effect.
    public bool StartupMayHaveOccurred => CurrentState.Events.Any(e => e.Kind == PublicationEventKind.StartRequested ||
        (CurrentState.Manifest.IisStatusAbsolved && e.Kind == PublicationEventKind.CopyStarted));
    public bool OwnerConfigurationMayHaveChanged => CurrentState.Events.Any(e => e.Kind == PublicationEventKind.ConfigurationHandoffStarted);
    public bool ConfigurationConfirmed => CurrentState.Events.Any(e => e.Kind == PublicationEventKind.ConfigurationConfirmed);
    public bool CleanupUnverified => CurrentState.Events.Any(e => e.Kind == PublicationEventKind.WorkspaceCleanupWarning);
    public bool FilesPublished => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.FilesPublished;
    public bool Succeeded => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.Succeeded;
    public bool RecoveryVerified => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.RecoveryVerified;
    public bool InterventionRequired => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.InterventionRequired;

    public static Fin<PublicationAttempt> Transform(Input input)
    {
        if (input.Id is null || input.Manifest is null || input.OpenedAt == default || input.Events.IsDefault ||
            input.Events.Any(e => e is null))
            return Error.New("Publication attempt requires identity, manifest, creation time and event history.");
        return Validate(input.Manifest, input.OpenedAt, input.Events)
            .Map(_ => new PublicationAttempt(NewState(input.Id, input.Manifest, input.OpenedAt,
                LanguageExt.Prelude.Seq<PublicationEvent>(input.Events.ToArray()))));
    }

    public static Fin<PublicationAttempt> Evolve(State old, State proposed)
    {
        if (old is null || proposed is null || old.Id != proposed.Id || old.Manifest != proposed.Manifest ||
            old.OpenedAt != proposed.OpenedAt ||
            proposed.Events.Count() != old.Events.Count() + 1 ||
            !old.Events.SequenceEqual(proposed.Events.Take(old.Events.Count())))
            return Error.New("Publication evolution must preserve the manifest, identity and complete prior history, appending exactly one event.");
        return Transform(new(old.Id, old.Manifest, old.OpenedAt, proposed.Events.ToImmutableArray()));
    }

    private static Fin<Unit> Validate(PublicationAttemptManifest manifest, DateTimeOffset openedAt, IEnumerable<PublicationEvent> history)
    {
        var order = manifest.Bindings.Topology.StartupOrder.ToArray();
        int copied = 0, healthy = 0;
        bool copyPending = false, startPending = false, startupRequested = false;
        bool failedBefore = false, recovering = false, terminal = false, cleanupStarted = false, cleanupFinished = false;
        bool handoffStarted = false, configurationConfirmed = false;
        var previousTime = openedAt;
        foreach (var item in history)
        {
            if (terminal || item.ObservedAt < previousTime)
                return Error.New("Journal cannot advance after its terminal event or move backward in time.");
            previousTime = item.ObservedAt;
            var kind = item.Kind;
            bool ResourceIs(int index) => index < order.Length &&
                item.Resource.Match(Some: r => r == order[index], None: () => false);

            if (kind == PublicationEventKind.InterventionRequired) { terminal = true; continue; }
            if (failedBefore)
            {
                if (kind == PublicationEventKind.RecoveryStarted && !recovering) { recovering = true; continue; }
                if (kind == PublicationEventKind.RecoveryVerified && recovering) { terminal = true; continue; }
                return Error.New("Failed or cancelled attempts cannot continue installation; only bounded recovery or intervention is admissible.");
            }
            if (kind == PublicationEventKind.FailedBeforeStartup || kind == PublicationEventKind.CancelledBeforeStartup)
            {
                if (startupRequested || handoffStarted || (manifest.IisStatusAbsolved && (copyPending || copied > 0)))
                    return Error.New("Startup or owner configuration changes may have occurred; explicit intervention is required, not automatic recovery.");
                failedBefore = true;
                continue;
            }
            if (kind == PublicationEventKind.CopyStarted && !startupRequested && !copyPending && ResourceIs(copied))
                copyPending = true;
            else if (kind == PublicationEventKind.CopyVerified && copyPending && ResourceIs(copied))
            { copyPending = false; copied++; }
            else if (kind == PublicationEventKind.ConfigurationHandoffStarted && manifest.ConfigurationHandoffRequired &&
                copied == order.Length && !copyPending && !handoffStarted && !startupRequested)
                handoffStarted = true;
            else if (kind == PublicationEventKind.ConfigurationConfirmed && handoffStarted && !configurationConfirmed)
                configurationConfirmed = true;
            else if (kind == PublicationEventKind.StartRequested && !manifest.IisStatusAbsolved && copied == order.Length &&
                (!manifest.ConfigurationHandoffRequired || configurationConfirmed) && !startPending && ResourceIs(healthy))
            { startupRequested = true; startPending = true; }
            else if (kind == PublicationEventKind.HealthVerified && startPending && ResourceIs(healthy))
            { startPending = false; healthy++; }
            else if (kind == PublicationEventKind.WorkspaceCleanupStarted &&
                (manifest.IisStatusAbsolved ? copied == order.Length && !copyPending : healthy == order.Length && !startPending) && !cleanupStarted)
                cleanupStarted = true;
            else if ((kind == PublicationEventKind.WorkspaceCleanupVerified || kind == PublicationEventKind.WorkspaceCleanupWarning) &&
                cleanupStarted && !cleanupFinished)
                cleanupFinished = true;
            else if (cleanupFinished && (manifest.IisStatusAbsolved ? kind == PublicationEventKind.FilesPublished : kind == PublicationEventKind.Succeeded))
                terminal = true;
            else return Error.New("Publication event is not admissible in the recorded installation sequence.");
        }
        return LanguageExt.Prelude.unit;
    }
}
