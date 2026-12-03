using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Independent event protocol. The initial-installation journal assumes every
// application is copied, and cannot represent this selective operation.
public sealed record DifferentialPublicationAttempt : DiscreteSpace<DifferentialPublicationAttempt>,
    Transformable<DifferentialPublicationAttempt.Input, DifferentialPublicationAttempt>,
    Evolvable<DifferentialPublicationAttempt, DifferentialPublicationAttempt.State>
{
    public readonly record struct Input(PublicationAttemptId Id, DifferentialAttemptManifest Manifest,
        DateTimeOffset OpenedAt, ImmutableArray<PublicationEvent> Events);

    public sealed record State
    {
        private State(PublicationAttemptId id, DifferentialAttemptManifest manifest,
            DateTimeOffset openedAt, Seq<PublicationEvent> events)
        {
            Id = id;
            Manifest = manifest;
            OpenedAt = openedAt;
            Events = events;
        }

        public PublicationAttemptId Id { get; }
        public DifferentialAttemptManifest Manifest { get; }
        public DateTimeOffset OpenedAt { get; }
        public Seq<PublicationEvent> Events { get; init; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern State NewState(PublicationAttemptId id, DifferentialAttemptManifest manifest,
        DateTimeOffset openedAt, Seq<PublicationEvent> events);

    private DifferentialPublicationAttempt(State state) => CurrentState = state;

    public State CurrentState { get; }
    public bool Succeeded => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.Succeeded;
    public bool RecoveryVerified => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.RecoveryVerified;
    public bool InterventionRequired => CurrentState.Events.LastOrDefault()?.Kind == PublicationEventKind.InterventionRequired;
    public bool Unresolved => !Succeeded && !RecoveryVerified;

    public static Fin<DifferentialPublicationAttempt> Transform(Input input)
    {
        if (input.Id is null || input.Manifest is null || input.OpenedAt == default ||
            input.Events.IsDefault || input.Events.Any(e => e is null))
            return Error.New("A differential attempt needs identity, manifest, creation time and event history.");
        return Validate(input.Manifest, input.OpenedAt, input.Events)
            .Map(_ => new DifferentialPublicationAttempt(NewState(input.Id, input.Manifest,
                input.OpenedAt, LanguageExt.Prelude.Seq<PublicationEvent>(input.Events.ToArray()))));
    }

    public static Fin<DifferentialPublicationAttempt> Evolve(State old, State proposed)
    {
        if (old is null || proposed is null || old.Id != proposed.Id || old.Manifest != proposed.Manifest ||
            old.OpenedAt != proposed.OpenedAt || proposed.Events.Count() != old.Events.Count() + 1 ||
            !old.Events.SequenceEqual(proposed.Events.Take(old.Events.Count())))
            return Error.New("Differential attempt must append exactly one event without changing prior history or accepted intent.");
        return Transform(new(old.Id, old.Manifest, old.OpenedAt, proposed.Events.ToImmutableArray()));
    }

    private static Fin<Unit> Validate(DifferentialAttemptManifest manifest, DateTimeOffset opened,
        IEnumerable<PublicationEvent> history)
    {
        var selected = manifest.Selected.Select(t => t.Application.Resource).ToArray();
        var prior = opened;
        int copied = 0, healthy = 0;
        bool copyPending = false, startPending = false, handoff = false, confirmed = false;
        bool conservationVerified = false, cleanupStarted = false, cleanupVerified = false;
        bool recovering = false, failed = false, terminal = false, started = false;

        foreach (var e in history)
        {
            if (terminal || e.ObservedAt < prior)
                return Error.New("Differential journal time or terminal sequence is invalid.");
            prior = e.ObservedAt;
            var kind = e.Kind;
            bool None() => e.Resource.IsNone;
            bool Resource(int n) => n < selected.Length && e.Resource.Match(
                Some: r => r == selected[n], None: () => false);

            if (kind == PublicationEventKind.InterventionRequired && None())
            { terminal = true; continue; }
            if (failed)
            {
                if (kind == PublicationEventKind.RecoveryStarted && !recovering && None())
                { recovering = true; continue; }
                if (kind == PublicationEventKind.RecoveryVerified && recovering && None())
                { terminal = true; continue; }
                return Error.New("A failed differential attempt allows only bounded recovery or intervention.");
            }
            if ((kind == PublicationEventKind.FailedBeforeStartup ||
                 kind == PublicationEventKind.CancelledBeforeStartup) && None() && !handoff && !started)
            { failed = true; continue; }
            if (kind == PublicationEventKind.CopyStarted && !handoff && !copyPending && Resource(copied))
                copyPending = true;
            else if (kind == PublicationEventKind.CopyVerified && copyPending && Resource(copied))
            { copyPending = false; copied++; }
            else if (kind == PublicationEventKind.ConfigurationHandoffStarted && None() &&
                copied == selected.Length && !copyPending && !handoff)
                handoff = true;
            else if (kind == PublicationEventKind.ConfigurationConfirmed && None() &&
                handoff && !confirmed)
                confirmed = true;
            else if (kind == PublicationEventKind.StartRequested && confirmed && !startPending && Resource(healthy))
            { started = true; startPending = true; }
            else if (kind == PublicationEventKind.HealthVerified && startPending && Resource(healthy))
            { startPending = false; healthy++; }
            else if (kind == PublicationEventKind.ConservedReverified && None() &&
                healthy == selected.Length && !startPending && !conservationVerified)
                conservationVerified = true;
            else if (kind == PublicationEventKind.WorkspaceCleanupStarted && None() &&
                conservationVerified && !cleanupStarted)
                cleanupStarted = true;
            else if (kind == PublicationEventKind.WorkspaceCleanupVerified && None() &&
                cleanupStarted && !cleanupVerified)
                cleanupVerified = true;
            else if (kind == PublicationEventKind.Succeeded && None() && cleanupVerified)
                terminal = true;
            else return Error.New("Differential journal event violates selective installation sequence.");
        }
        return LanguageExt.Prelude.unit;
    }
}
