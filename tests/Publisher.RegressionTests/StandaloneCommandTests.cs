using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class StandaloneCommandTests
{
    [Theory]
    [InlineData("Bogus", "--root", @"D:\Serviu\Publishing", "--first-port", "45100")]
    [InlineData("Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "bad")]
    public void Invalid_standalone_inputs_reject_without_writing(string environment,
        string rootFlag, string root, string portFlag, string port)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = CommandLine.Run(["install", "example/composition", "v0.1",
            environment, rootFlag, root, portFlag, port], output, error);
        Assert.Equal(2, code);
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void Standalone_apply_stays_disabled_until_durable_installation_is_implemented()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, CommandLine.Run(["install", "example/composition", "v0.1",
            "Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "45100", "--apply"],
            output, error));
        Assert.Empty(output.ToString());
        Assert.Contains("unavailable", error.ToString());
    }

    [Fact]
    public void Standalone_help_exposes_profile_free_install_command()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run(["--help"], output, error));
        Assert.Contains("install OWNER/REPO TAG ENV --root PATH", output.ToString());
    }
}
