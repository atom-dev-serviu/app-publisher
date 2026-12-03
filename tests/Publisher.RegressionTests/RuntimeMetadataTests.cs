using System.Text.Json;
using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class RuntimeMetadataTests
{
    [Theory]
    [InlineData("Minor", false)]
    [InlineData("LatestPatch", false)]
    [InlineData("Disable", true)]
    public void Supported_policies_are_explicit(string policy, bool exact)
    {
        using var doc = JsonDocument.Parse("{\"runtimeOptions\":{\"tfm\":\"net10.0\",\"rollForward\":\"" + policy +
            "\",\"frameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.3\"},{\"name\":\"Microsoft.AspNetCore.App\",\"version\":\"10.0.3\"}]}}");
        var observation = DotnetArtifactRuntimeInspector.ReadRuntimeConfig("app-a", "App.dll", doc.RootElement);
        Assert.Equal(exact, observation.ExactVersionOnly);
        Assert.Equal(2, observation.Frameworks.Length);
    }

    [Theory]
    [InlineData("""{"runtimeOptions":{"tfm":"net10.0","rollForward":"LatestMajor","frameworks":[]}}""")]
    [InlineData("""{"runtimeOptions":{"tfm":"net10.0","includedFrameworks":[]}}""")]
    [InlineData("""{"runtimeOptions":{"tfm":"net10.0","frameworks":[{"name":"Microsoft.NETCore.App","version":"10.0.0","rollForward":"Major"}]}}""")]
    public void Unsupported_policies_or_self_contained_artifacts_fail_closed(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.ThrowsAny<Exception>(() => DotnetArtifactRuntimeInspector.ReadRuntimeConfig("app-a", "App.dll", doc.RootElement));
    }
}
