using LanguageExt;
using Publisher.Grounding;
using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class ProfilePreparationDiagnosticsTests
{
    [Fact]
    public void Capture_preserves_failure_and_renders_safe_compiler_evidence()
    {
        var diagnostic = new ProfilePreparationDiagnostics();
        var error = new PreparationCommandFailedException(new("build", "endorsment", "Hosting.csproj",
            1, 150, "CSharpFailure", ["CS1061"]));
        var effect = diagnostic.Capture(IO.lift<Unit>(() => throw error), "Build");
        Assert.ThrowsAny<Exception>(() => effect.Run());
        using var writer = new StringWriter();
        Assert.Equal(4, diagnostic.Write(writer, "generic"));
        Assert.Contains("BLD06", writer.ToString());
        Assert.Contains("CS1061", writer.ToString());
        Assert.Contains("endorsment", writer.ToString());
    }

    [Fact]
    public void Unknown_exception_message_is_not_printed()
    {
        var diagnostic = new ProfilePreparationDiagnostics();
        diagnostic.Remember(new IOException("password=private-value"), "Source acquisition");
        using var writer = new StringWriter();
        Assert.Equal(4, diagnostic.Write(writer, "generic"));
        Assert.DoesNotContain("private-value", writer.ToString());
        Assert.Contains("Source acquisition", writer.ToString());
    }
}
