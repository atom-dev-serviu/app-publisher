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
    public void Duplicate_apply_switch_is_rejected_before_source_access_or_writes()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, CommandLine.Run(["install", "example/composition", "v0.1",
            "Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "45100",
            "--apply", "--apply"], output, error));
        Assert.Empty(output.ToString());
        Assert.Contains("Specify exactly one", error.ToString());
    }

    [Fact]
    public void Malformed_apply_requires_no_live_source_or_iis_state()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, CommandLine.Run(["install", "example/composition", "v0.1",
            "Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "not-a-port",
            "--apply"], output, error));
        Assert.Empty(output.ToString());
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
