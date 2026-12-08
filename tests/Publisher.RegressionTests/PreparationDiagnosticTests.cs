using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class PreparationDiagnosticTests
{
    [Fact]
    public void Recognized_codes_survive_stream_boundaries_without_leaking_untrusted_output()
    {
        var codes = new SafeBuildOutputCodes();
        codes.Observe("secret=github_pat_DO_NOT_LEAK and C");
        codes.Observe("S1002, NU1301, MSB3073, TS2304.");
        Assert.Equal(["CS1002", "MSB3073", "NU1301", "TS2304"], codes.Codes);
        Assert.Equal("NuGetFailure", SafeBuildOutputCodes.Failure("build", false, codes.Codes, false));
        var diagnostic = new PreparationCommandDiagnostic(
            "build", "example-product", "src/Example.csproj", 1, 123,
            SafeBuildOutputCodes.Failure("build", false, codes.Codes, false), codes.Codes);
        var safe = new PreparationCommandFailedException(diagnostic).Message;
        Assert.DoesNotContain("github_pat_DO_NOT_LEAK", safe);
        Assert.DoesNotContain("secret=", safe);
        Assert.Contains("example-product", safe);
        Assert.Contains("NU1301", safe);
    }

    [Fact]
    public void Failure_category_requires_explicit_tool_evidence()
    {
        Assert.Equal("BuildFailed", SafeBuildOutputCodes.Failure("build", false, [], false));
        Assert.Equal("RestoreFailed", SafeBuildOutputCodes.Failure("restore", false, [], false));
        Assert.Equal("PublishFailed", SafeBuildOutputCodes.Failure("publish", false, [], false));
        Assert.Equal("ProcessTimeout", SafeBuildOutputCodes.Failure("build", true, ["CS1002"], false));
        Assert.Equal("CSharpFailure", SafeBuildOutputCodes.Failure("build", false, ["CS1002"], false));
        Assert.Equal("FrontendFailure", SafeBuildOutputCodes.Failure("build", false, ["TS2304"], false));
        var codes = new SafeBuildOutputCodes();
        codes.Observe("npm ERR! synthetic failure");
        Assert.True(codes.HasFrontendFailure);
        Assert.Equal("FrontendFailure", SafeBuildOutputCodes.Failure("build", false, [], codes.HasFrontendFailure));
    }

    [Fact]
    public async Task Draining_does_not_capture_arbitrary_output()
    {
        using var reader = new StreamReader(new MemoryStream(
            System.Text.Encoding.UTF8.GetBytes("my-secret=hidden\nerror CS0246: unresolved\n")));
        var result = await SafeBuildOutputCodes.Drain(reader);
        Assert.Equal(["CS0246"], result.Codes);
        Assert.DoesNotContain("hidden", string.Join("", result.Codes));
    }
}
