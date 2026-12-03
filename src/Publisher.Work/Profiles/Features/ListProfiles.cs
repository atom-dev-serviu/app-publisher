using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class ListProfiles : Feature<ListProfiles, ListProfiles.Algebra, ListProfiles.Request, ListProfiles.Response>
{
    public interface Algebra { IO<System.Collections.Immutable.ImmutableArray<Profile>> List(); }
    public sealed record Request();
    public sealed class Response
    {
        private Response(System.Collections.Immutable.ImmutableArray<Profile> value) => Profiles = value;
        public System.Collections.Immutable.ImmutableArray<Profile> Profiles { get; }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(System.Collections.Immutable.ImmutableArray<Profile> value);

    public static Eff<Algebra, Response> Get(Request request) =>
        Eff<Algebra, Response>.LiftIO(alg => alg.List().Map(NewResponse));
}
