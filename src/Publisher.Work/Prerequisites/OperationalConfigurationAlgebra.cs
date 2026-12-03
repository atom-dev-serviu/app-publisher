using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Prerequisites.Features;

namespace Publisher.Work.Prerequisites;

public sealed class OperationalConfigurationAlgebra(Func<PreparationWorkspace, IO<OperationalConfigurationDeclaration>> read,
    Func<StagedInitialInstallation, OperationalConfigurationContract, IO<OperationalConfigurationObservation>> observe)
    : CheckOperationalConfiguration.Algebra
{
    public IO<OperationalConfigurationDeclaration> ReadContract(PreparationWorkspace workspace) => read(workspace);
    public IO<OperationalConfigurationObservation> Observe(StagedInitialInstallation stage, OperationalConfigurationContract contract) =>
        observe(stage, contract);
}
