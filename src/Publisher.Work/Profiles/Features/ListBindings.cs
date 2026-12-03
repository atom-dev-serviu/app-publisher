using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class ListBindings : Feature<ListBindings, ListBindings.Algebra, ListBindings.Request, ListBindings.Response>
{
    public interface Algebra : GetProfile.Algebra
    {
        IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment);
    }
    public sealed record Request(ProfileName Profile, DeploymentEnvironment Environment);
    public sealed class Response
    {
        private Response(ImmutableArray<DeploymentBinding> bindings) => Bindings = bindings;
        public ImmutableArray<DeploymentBinding> Bindings { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(ImmutableArray<DeploymentBinding> bindings);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from profile in GetProfile.Get(new(request.Profile)).RunIO(alg)
        from _ in profile.Profile.RequireEnvironment(request.Environment)
        from bindings in alg.List(request.Profile, request.Environment)
        select NewResponse(bindings);
}
