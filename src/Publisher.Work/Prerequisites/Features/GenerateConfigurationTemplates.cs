using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Profiles.Features;
using Publisher.Work.Sources.Features;
using VSlices.Work;

namespace Publisher.Work.Prerequisites.Features;

public sealed class GenerateConfigurationTemplates : Feature<GenerateConfigurationTemplates, GenerateConfigurationTemplates.Algebra,
    GenerateConfigurationTemplates.Request, GenerateConfigurationTemplates.Response>
{
    public interface Algebra : ResolvePublicationTag.Algebra
    {
        IO<VerifiedConfigurationDeclaration> ReadDeclaration(ResolvedPublicationTag version);
        IO<string> CreateTemplates(Profile profile, DeploymentEnvironment environment, OperationalConfigurationContract contract);
    }
    public sealed record Request(ProfileName Profile, PublicationTag Tag, DeploymentEnvironment Environment);
    public sealed class Response
    {
        private Response(OperationalConfigurationContract contract, string directory)
        { Contract = contract; Directory = directory; }
        public OperationalConfigurationContract Contract { get; }
        public string Directory { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(OperationalConfigurationContract contract, string directory);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from profile in GetProfile.Get(new(request.Profile)).RunIO(alg)
        from _ in profile.Profile.RequireEnvironment(request.Environment)
        from version in ResolvePublicationTag.Get(new(request.Profile, request.Tag)).RunIO(alg)
        from declaration in alg.ReadDeclaration(version.Version)
        from source in VersionedComposition.Transform(new(version.Version, declaration.Source))
        from contract in OperationalConfigurationContract.Transform(new(source, declaration.Declaration))
        from directory in alg.CreateTemplates(profile.Profile, request.Environment, contract)
        select NewResponse(contract, directory);
}
