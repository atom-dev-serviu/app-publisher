using Publisher.Work.Prerequisites;

namespace Publisher.Grounding;

public sealed class StagedPrerequisiteInspector
{
    public StagedPrerequisiteAlgebra CreateAlgebra() =>
        new(new IisHostPrerequisiteInspector().Observe, new DotnetArtifactRuntimeInspector().Observe);
}
