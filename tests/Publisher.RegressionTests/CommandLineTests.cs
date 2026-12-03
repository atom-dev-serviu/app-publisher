using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("--help", "Usage: app-publisher")]
    [InlineData("scope", "Coordinated IIS publication is not implemented")]
    public void Informational_commands_succeed(string command, string expected)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run([command], output, error));
        Assert.Contains(expected, output.ToString());
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Sql_inspection_command_is_no_longer_supported_and_does_not_read_credentials()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-secret");
        Assert.Equal(2, CommandLine.Run(["database", "check", "Example", "--sql-connection-stdin"], output, error, input: input));
        Assert.Equal("synthetic-secret", input.ReadLine());
        Assert.DoesNotContain("synthetic-secret", output.ToString() + error.ToString());
        output.GetStringBuilder().Clear();
        error.GetStringBuilder().Clear();
        Assert.Equal(0, CommandLine.Run(["--help"], output, error));
        Assert.DoesNotContain("database check", output.ToString());
    }

    [Fact]
    public void Manual_publication_requires_explicit_absolution_and_apply_before_accessing_credentials()
    {
        foreach (var flags in new[] { new[] { "--apply" }, new[] { "--absolve-iis-status" },
            new[] { "--absolve-iis-status", "--apply", "--apply" } })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("synthetic-secret");
            Assert.Equal(2, CommandLine.Run(new[] { "publish", "demo", "v0.1", "Staging", "--github-token-stdin" }
                .Concat(flags).ToArray(), output, error, input: input));
            Assert.Equal("synthetic-secret", input.ReadLine());
            Assert.Contains("--absolve-iis-status", error.ToString());
        }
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
