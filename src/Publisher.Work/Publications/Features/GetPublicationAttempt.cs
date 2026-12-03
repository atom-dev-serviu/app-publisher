using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

public sealed class GetPublicationAttempt : Feature<GetPublicationAttempt, GetPublicationAttempt.Algebra,
    GetPublicationAttempt.Request, GetPublicationAttempt.Response>
{
    public interface Algebra { IO<Option<PublicationAttempt>> Find(PublicationAttemptId id); }
    public sealed record Request(PublicationAttemptId Id);
    public sealed class Response
    {
        private Response(PublicationAttempt attempt) => Attempt = attempt;
        public PublicationAttempt Attempt { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from found in alg.Find(request.Id)
        from attempt in found.Match<Fin<PublicationAttempt>>(
            Some: value => Fin.Succ(value),
            None: () => Fin.Fail<PublicationAttempt>(Error.New("Publication attempt was not found.")))
        select NewResponse(attempt);
}
