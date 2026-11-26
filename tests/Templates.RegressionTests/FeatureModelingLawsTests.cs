using Templates.Work.Items.Features;
using VSlices.Work.Laws;

namespace Templates.RegressionTests;

public sealed class FeatureModelingLawsTests
{
    [Fact]
    public void Every_feature_satisfies_framework_modeling_laws()
    {
        var violations = FeatureModelingLaws.InspectDefinitions(
            typeof(CreateItem).Assembly,
            "Templates.Work.Items.Features");

        Assert.True(
            violations.Count == 0,
            "Feature Modeling Laws failed:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }

    [Theory]
    [InlineData(typeof(CreateItem))]
    [InlineData(typeof(ReadItem))]
    [InlineData(typeof(UpdateItem))]
    [InlineData(typeof(DeleteItem))]
    public void Each_feature_owns_a_valid_nominal_contract(Type feature) =>
        Assert.Empty(FeatureModelingLaws.Inspect(feature));
}
