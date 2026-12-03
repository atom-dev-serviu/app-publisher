using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class GetProfile : Feature<GetProfile, GetProfile.Algebra, GetProfile.Request, GetProfile.Response>
{
    public interface Algebra { IO<Option<Profile>> Find(ProfileName name); }
    public sealed record Request(ProfileName Name);
    public sealed class Response
    {
        private Response(Profile value) => Profile = value;
        public Profile Profile { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(Profile value);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from found in alg.Find(request.Name)
        from profile in found.Match<Fin<Profile>>(
            Some: value => Fin.Succ(value),
            None: () => Fin.Fail<Profile>(Error.New("Profile not found.")))
        select NewResponse(profile);
}
