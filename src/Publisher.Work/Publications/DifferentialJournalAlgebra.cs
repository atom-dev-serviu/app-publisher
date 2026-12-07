using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications.Features;

namespace Publisher.Work.Publications;

public sealed class DifferentialJournalAlgebra(Func<IO<Guid>> newId,
    Func<IO<DateTimeOffset>> now,
    Func<DifferentialPublicationAttempt, IO<bool>> create,
    Func<PublicationAttemptId, IO<Option<DifferentialPublicationAttempt>>> find,
    Func<DifferentialPublicationAttempt, DifferentialPublicationAttempt, IO<bool>> advance,
    Func<IO<ImmutableArray<DifferentialPublicationAttempt>>> list)
    : OpenDifferentialAttempt.Algebra, RecordDifferentialEvent.Algebra
{
    public IO<Guid> NewId() => newId();
    public IO<DateTimeOffset> Now() => now();
    public IO<bool> TryCreate(DifferentialPublicationAttempt attempt) => create(attempt);
    public IO<Option<DifferentialPublicationAttempt>> Find(PublicationAttemptId id) => find(id);
    public IO<bool> TryAdvance(DifferentialPublicationAttempt expected, DifferentialPublicationAttempt next) =>
        advance(expected, next);
    public IO<ImmutableArray<DifferentialPublicationAttempt>> List() => list();
}
