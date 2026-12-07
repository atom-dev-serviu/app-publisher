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
        Assert.Contains("--github-token-stdin", error.ToString());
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
    public void Standalone_requires_both_credential_channels_before_source_access()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = ["install", "example/composition", "v0.1", "Staging",
            "--root", @"D:\Serviu\Publishing", "--first-port", "45100"];
        Assert.Equal(2, CommandLine.Run(args, output, error));
        Assert.Contains("--github-token-stdin", error.ToString());
        error.GetStringBuilder().Clear();
        Assert.Equal(2, CommandLine.Run([.. args, "--github-gcm",
            "--nuget-credentials-stdin", "GitHub"], output, error));
        Assert.Contains("forbidden", error.ToString());
        error.GetStringBuilder().Clear();
        Assert.Equal(2, CommandLine.Run([.. args, "--apply", "--github-token-stdin",
            "--nuget-credentials-stdin", "GitHub",
            "--nuget-credentials-stdin", "github"], output, error));
        Assert.Contains("once", error.ToString());
    }

    [Fact]
    public void Standalone_does_not_echo_explicit_secret_values()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] args = ["install", "example/composition", "v0.1", "Staging",
            "--root", @"D:\Serviu\Publishing", "--first-port", "45100",
            "--github-token-stdin", "--nuget-credentials-stdin", "GitHub"];
        Assert.Equal(2, CommandLine.Run([.. args, "--apply"], output, error, input: new StringReader("\n")));
        Assert.Contains("fine-grained PAT is required", error.ToString());
        error.GetStringBuilder().Clear();
        Assert.Equal(2, CommandLine.Run([.. args, "--apply"], output, error,
            input: new StringReader("synthetic-repo-secret\nuser\n")));
        Assert.Contains("Missing or invalid explicit GitHub Packages", error.ToString());
        Assert.DoesNotContain("synthetic-repo-secret", error.ToString());
        Assert.DoesNotContain("synthetic-repo-secret", output.ToString());
    }

    [Fact]
    public void Preview_disallows_package_credentials_without_reading_input()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("not-consumed");
        Assert.Equal(2, CommandLine.Run(["install", "example/composition", "v0.1",
            "Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "45100",
            "--github-token-stdin", "--nuget-credentials-stdin", "GitHub"],
            output, error, input: input));
        Assert.Equal("not-consumed", input.ReadLine());
        Assert.Contains("only with --apply", error.ToString());
    }

    [Fact]
    public void Apply_requires_package_credentials_before_reading_input()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("not-consumed");
        Assert.Equal(2, CommandLine.Run(["install", "example/composition", "v0.1",
            "Staging", "--root", @"D:\Serviu\Publishing", "--first-port", "45100",
            "--github-token-stdin", "--apply"], output, error, input: input));
        Assert.Equal("not-consumed", input.ReadLine());
        Assert.Contains("--nuget-credentials-stdin", error.ToString());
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
