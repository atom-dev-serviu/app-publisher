using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

// Observed durable history; not a claim that an unfinished process is dead.
public sealed class ListPublicationAttempts : Feature<ListPublicationAttempts, ListPublicationAttempts.Algebra,
    ListPublicationAttempts.Request, ListPublicationAttempts.Response>
{
    public interface Algebra { IO<ImmutableArray<PublicationAttempt>> List(); }
    public sealed record Request();
    public sealed class Response
    {
        private Response(ImmutableArray<PublicationAttempt> attempts) => Attempts = attempts;
        public ImmutableArray<PublicationAttempt> Attempts { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(ImmutableArray<PublicationAttempt> attempts);
    public static Eff<Algebra, Response> Get(Request request) =>
        Eff<Algebra, Response>.LiftIO(alg => alg.List().Map(attempts =>
            NewResponse(attempts.OrderBy(a => a.CurrentState.OpenedAt).ThenBy(a => a.CurrentState.Id.Value).ToImmutableArray())));
}
