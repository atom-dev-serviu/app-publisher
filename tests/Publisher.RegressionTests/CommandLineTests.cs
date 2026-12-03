using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("--help", "Usage: app-publisher")]
    [InlineData("scope", "publication is not implemented")]
    public void Informational_commands_succeed(string command, string expected)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run([command], output, error));
        Assert.Contains(expected, output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Unknown_command_fails_without_claiming_publication()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, CommandLine.Run(["publish"], output, error));
        Assert.Empty(output.ToString());
        Assert.Contains("No publication was performed", error.ToString());
    }
}
