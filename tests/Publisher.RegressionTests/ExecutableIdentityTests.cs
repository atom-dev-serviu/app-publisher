using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class ExecutableIdentityTests
{
    [Fact]
    public void Version_is_available_without_credentials()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run(["--version"], output, error));
        Assert.StartsWith("App Publisher ", output.ToString());
        Assert.Equal("", error.ToString());
    }
}
