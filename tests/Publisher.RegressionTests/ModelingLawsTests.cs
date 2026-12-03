using System.Reflection;
using VSlices.Spaces.Laws;
using VSlices.Work.Laws;

namespace Publisher.RegressionTests;

public sealed class ModelingLawsTests
{
    // The projects intentionally have no domain definitions yet.
    // These checks become substantive as definitions are added.
    [Fact]
    public void SpacesModelingLawsTests() =>
        Assert.Empty(SpaceModelingLaws.InspectDefinitions(
            Assembly.Load("Publisher.Spaces"), "Publisher.Spaces.Definitions"));

    [Fact]
    public void FeatureModelingLawsTests() =>
        Assert.Empty(FeatureModelingLaws.InspectDefinitions(
            Assembly.Load("Publisher.Work"), "Publisher.Work"));
}
