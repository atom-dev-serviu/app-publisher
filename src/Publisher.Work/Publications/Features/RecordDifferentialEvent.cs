using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Spaces;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

public sealed class RecordDifferentialEvent : Feature<RecordDifferentialEvent,
    RecordDifferentialEvent.Algebra, RecordDifferentialEvent.Request, RecordDifferentialEvent.Response>
{
    public interface Algebra
    {
        IO<Option<DifferentialPublicationAttempt>> Find(PublicationAttemptId id);
        IO<DateTimeOffset> Now();
        IO<bool> TryAdvance(DifferentialPublicationAttempt expected, DifferentialPublicationAttempt proposed);
    }

    public sealed record Request(PublicationAttemptId Id, PublicationEventKind Kind,
        Option<ApplicationResourceReference> Resource);
    public sealed class Response
    {
        private Response(DifferentialPublicationAttempt attempt) => Attempt = attempt;
        public DifferentialPublicationAttempt Attempt { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DifferentialPublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from found in alg.Find(request.Id)
        from attempt in found.Match<Fin<DifferentialPublicationAttempt>>(
            Some: value => Fin.Succ(value),
            None: () => Fin.Fail<DifferentialPublicationAttempt>(Error.New("Differential attempt does not exist.")))
        from now in alg.Now()
        from entry in PublicationEvent.Transform(new(request.Kind, request.Resource, now))
        from next in attempt.Update(old => old with
        {
            Events = LanguageExt.Prelude.Seq<PublicationEvent>(old.Events.Append(entry).ToArray())
        })
        from written in alg.TryAdvance(attempt, next)
        from accepted in written ? Fin.Succ(NewResponse(next))
            : Fin.Fail<Response>(Error.New("Differential journal changed or could not be persisted. Stop before any further effect."))
        select accepted;
}
