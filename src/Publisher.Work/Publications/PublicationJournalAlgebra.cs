using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Publications.Features;

namespace Publisher.Work.Publications;

public sealed class PublicationJournalAlgebra(Func<IO<Guid>> newId, Func<IO<DateTimeOffset>> now,
    Func<PublicationAttempt, IO<bool>> create, Func<PublicationAttemptId, IO<Option<PublicationAttempt>>> find,
    Func<PublicationAttempt, PublicationAttempt, IO<bool>> advance)
    : OpenPublicationAttempt.Algebra, GetPublicationAttempt.Algebra, RecordPublicationEvent.Algebra
{
    public IO<Guid> NewId() => newId();
    public IO<DateTimeOffset> Now() => now();
    public IO<bool> TryCreate(PublicationAttempt attempt) => create(attempt);
    public IO<Option<PublicationAttempt>> Find(PublicationAttemptId id) => find(id);
    public IO<bool> TryAdvance(PublicationAttempt expected, PublicationAttempt proposed) => advance(expected, proposed);
}
