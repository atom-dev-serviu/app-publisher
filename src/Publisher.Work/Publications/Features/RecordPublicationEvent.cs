using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Spaces;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

public sealed class RecordPublicationEvent : Feature<RecordPublicationEvent, RecordPublicationEvent.Algebra,
    RecordPublicationEvent.Request, RecordPublicationEvent.Response>
{
    public interface Algebra : GetPublicationAttempt.Algebra
    {
        IO<DateTimeOffset> Now();
        IO<bool> TryAdvance(PublicationAttempt expected, PublicationAttempt proposed);
    }
    public sealed record Request(PublicationAttemptId Id, PublicationEventKind Kind, Option<ApplicationResourceReference> Resource);
    public sealed class Response
    {
        private Response(PublicationAttempt attempt) => Attempt = attempt;
        public PublicationAttempt Attempt { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from existing in GetPublicationAttempt.Get(new(request.Id)).RunIO(alg)
        from now in alg.Now()
        from entry in PublicationEvent.Transform(new(request.Kind, request.Resource, now))
        from next in existing.Attempt.Update(old => old with
        {
            Events = LanguageExt.Prelude.Seq<PublicationEvent>(old.Events.Append(entry).ToArray())
        })
        from written in alg.TryAdvance(existing.Attempt, next)
        from result in written ? Fin.Succ(NewResponse(next))
            : Fin.Fail<Response>(Error.New("Publication history changed or could not be persisted. Stop and reconcile before any further effect."))
        select result;
}
