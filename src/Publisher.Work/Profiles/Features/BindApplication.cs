using System.Runtime.CompilerServices;
using LanguageExt;
using LanguageExt.Common;
using Publisher.Spaces.Definitions;
using VSlices.Work;

namespace Publisher.Work.Profiles.Features;

public sealed class BindApplication : Feature<BindApplication, BindApplication.Algebra, BindApplication.Request, BindApplication.Response>
{
    public interface Algebra : GetProfile.Algebra { IO<bool> TryBind(DeploymentBinding binding); }
    public sealed record Request(DeploymentBinding Binding);
    public sealed class Response
    {
        private Response(DeploymentBinding binding) => Binding = binding;
        public DeploymentBinding Binding { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(DeploymentBinding binding);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from profile in GetProfile.Get(new(request.Binding.Profile)).RunIO(alg)
        from _ in profile.Profile.RequireEnvironment(request.Binding.Environment)
        from created in alg.TryBind(request.Binding)
        from result in created ? Fin.Succ(NewResponse(request.Binding))
            : Fin.Fail<Response>(Error.New("An environment binding already exists for this resource."))
        select result;
}
