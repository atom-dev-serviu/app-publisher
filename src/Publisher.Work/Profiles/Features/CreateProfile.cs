using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class CreateProfile : Feature<CreateProfile, CreateProfile.Algebra, CreateProfile.Request, CreateProfile.Response>
{
    public interface Algebra { IO<bool> TryCreate(Profile profile); }
    public sealed record Request(Profile Profile);
    public sealed class Response
    {
        private Response(Profile value) => Profile = value;
        public Profile Profile { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Profile value);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from created in alg.TryCreate(request.Profile)
        from result in created
            ? Fin.Succ(NewResponse(request.Profile))
            : Fin.Fail<Response>(Error.New("Profile already exists."))
        select result;
}
