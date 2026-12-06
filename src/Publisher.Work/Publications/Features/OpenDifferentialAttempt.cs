using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Publications.Features;

// Opening records durable intent. This feature never touches IIS or installed files.
public sealed class OpenDifferentialAttempt : Feature<OpenDifferentialAttempt, OpenDifferentialAttempt.Algebra,
    OpenDifferentialAttempt.Request, OpenDifferentialAttempt.Response>
{
    public interface Algebra
    {
        IO<Guid> NewId();
        IO<DateTimeOffset> Now();
        IO<bool> TryCreate(DifferentialPublicationAttempt attempt);
    }

    public sealed record Request(StagedDifferentialPreparation Stage);
    public sealed class Response
    {
        private Response(DifferentialPublicationAttempt attempt) => Attempt = attempt;
        public DifferentialPublicationAttempt Attempt { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DifferentialPublicationAttempt attempt);

    public static Eff<Algebra, Response> Get(Request request) =>
        from manifest in DifferentialAttemptManifest.FromStage(request.Stage)
        from alg in runtime<Algebra>()
        from rawId in alg.NewId()
        from id in PublicationAttemptId.Transform(new(rawId))
        from now in alg.Now()
        from attempt in DifferentialPublicationAttempt.Transform(new(id, manifest, now, []))
        from admitted in alg.TryCreate(attempt)
        from result in admitted ? Fin.Succ(NewResponse(attempt))
            : Fin.Fail<Response>(Error.New("Differential attempt could not be exclusively admitted. No copy is authorized."))
        select result;
}
