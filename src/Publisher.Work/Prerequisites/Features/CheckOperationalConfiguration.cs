using System.Runtime.CompilerServices;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using VSlices.Work;

namespace Publisher.Work.Prerequisites.Features;

public sealed class CheckOperationalConfiguration : Feature<CheckOperationalConfiguration, CheckOperationalConfiguration.Algebra,
    CheckOperationalConfiguration.Request, CheckOperationalConfiguration.Response>
{
    public interface Algebra
    {
        IO<OperationalConfigurationDeclaration> ReadContract(PreparationWorkspace workspace);
        IO<OperationalConfigurationObservation> Observe(StagedInitialInstallation stage, OperationalConfigurationContract contract);
    }
    public sealed record Request(StagedInitialInstallation Stage);
    public sealed class Response
    {
        private Response(CheckedOperationalConfiguration configuration) => Configuration = configuration;
        public CheckedOperationalConfiguration Configuration { get; }
    }
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern Response NewResponse(CheckedOperationalConfiguration configuration);

    public static Eff<Algebra, Response> Get(Request request) =>
        from alg in runtime<Algebra>()
        from declaration in alg.ReadContract(request.Stage.Preparation.Workspace)
        from contract in OperationalConfigurationContract.Transform(new(request.Stage.Plan.Composition, declaration))
        from observation in alg.Observe(request.Stage, contract)
        from accepted in CheckedOperationalConfiguration.Transform(new(request.Stage, contract, observation))
        select NewResponse(accepted);
}
