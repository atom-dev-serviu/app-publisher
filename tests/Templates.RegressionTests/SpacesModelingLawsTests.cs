using Templates.Spaces.Definitions;
using VSlices.Spaces.Laws;

namespace Templates.RegressionTests;

public sealed class SpacesModelingLawsTests
{
    [Fact]
    public void Every_space_definition_satisfies_framework_modeling_laws()
    {
        var violations = SpaceModelingLaws.InspectDefinitions(
            typeof(Item).Assembly,
            "Templates.Spaces.Definitions");

        Assert.True(
            violations.Count == 0,
            "Space Modeling Laws failed. Each diagnostic links to its architectural rationale:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }
}
