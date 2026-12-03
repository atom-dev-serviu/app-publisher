using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

public sealed class OpenPublicationAttempt : Feature<OpenPublicationAttempt, OpenPublicationAttempt.Algebra,
    OpenPublicationAttempt.Request, OpenPublicationAttempt.Response>
{
    public interface Algebra
    {
        IO<Guid> NewId();
        IO<DateTimeOffset> Now();
        IO<bool> TryCreate(PublicationAttempt attempt);
    }
    public sealed record Request(StagedInitialInstallation Stage);
    public sealed class Response
    {
        private Response(PublicationAttempt attempt) => Attempt = attempt;
        public PublicationAttempt Attempt { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(PublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from manifest in PublicationAttemptManifest.Transform(new(request.Stage.Plan.Bindings, request.Stage.Preparation, request.Stage.Plan.IisStatusAbsolved, !request.Stage.Plan.IisStatusAbsolved))
        from rawId in alg.NewId()
        from id in PublicationAttemptId.Transform(new(rawId))
        from now in alg.Now()
        from attempt in PublicationAttempt.Transform(new(id, manifest, now, []))
        from written in alg.TryCreate(attempt)
        from result in written ? Fin.Succ(NewResponse(attempt))
            : Fin.Fail<Response>(Error.New("Publication attempt could not be exclusively registered."))
        select result;
}
