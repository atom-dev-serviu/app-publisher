using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class RegisterGeneratedProfile : Feature<RegisterGeneratedProfile, RegisterGeneratedProfile.Algebra,
    RegisterGeneratedProfile.Request, RegisterGeneratedProfile.Response>
{
    public interface Algebra { IO<bool> TryCreateConfigured(GeneratedProfile profile); }
    public sealed record Request(GeneratedProfile Profile);
    public sealed class Response
    {
        private Response(Profile profile) => Profile = profile;
        public Profile Profile { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Profile profile);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from created in alg.TryCreateConfigured(request.Profile)
        from result in created ? Fin.Succ(NewResponse(request.Profile.Profile))
            : Fin.Fail<Response>(Error.New("Profile already exists; generation cannot overwrite it."))
        select result;
}
