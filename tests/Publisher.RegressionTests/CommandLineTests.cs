using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("--help", "Usage: app-publisher")]
    [InlineData("scope", "coordinated local loopback IIS installation")]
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

    [Theory]
    [InlineData("prepare", "--nuget-credentials-stdin", "")]
    [InlineData("prepare", "--nuget-credentials-stdin", "--github-token-stdin")]
    [InlineData("stage", "--nuget-credentials-stdin", "bad source")]
    [InlineData("stage", "--nuget-credentials-stdin", "feed;bad")]
    [InlineData("prepare", "--nuget-credentials-stdin", "feed=bad")]
    public void Invalid_feed_flags_do_not_consume_credentials(string command, string flag, string source)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-secret");
        Assert.Equal(2, CommandLine.Run([command, "demo", "v0.1", "Staging",
            "--github-token-stdin", flag, source], output, error, input: input));
        Assert.Equal("synthetic-secret", input.ReadLine());
        Assert.DoesNotContain("synthetic-secret", output.ToString() + error.ToString());
    }

    [Fact]
    public void Duplicate_sources_and_unsupported_commands_do_not_consume_credentials()
    {
        foreach (var args in new[]
        {
            new[] { "prepare", "demo", "v0.1", "Staging", "--nuget-credentials-stdin", "feed", "--nuget-credentials-stdin", "FEED" },
            new[] { "prepare", "demo", "v0.1", "Staging", "--nuget-credentials-stdin" },
            new[] { "plan", "demo", "v0.1", "Staging", "--nuget-credentials-stdin", "feed" },
            new[] { "publish", "demo", "v0.1", "Staging", "--nuget-credentials-stdin", "feed" }
        })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("synthetic-secret");
            Assert.Equal(2, CommandLine.Run(args, output, error, input: input));
            Assert.Equal("synthetic-secret", input.ReadLine());
        }
    }

    [Fact]
    public void Multiple_feeds_read_after_git_token_without_echo_and_fail_before_effects_on_invalid_secret()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-git\nuser1\nsynthetic-password\nuser2\ninvalid;secret\nremaining");
        Assert.Equal(2, CommandLine.Run(["prepare", "demo", "v0.1", "Staging",
            "--nuget-credentials-stdin", "feed1", "--github-token-stdin",
            "--nuget-credentials-stdin", "feed2"], output, error, input: input));
        Assert.Equal("remaining", input.ReadLine());
        Assert.Contains("Invalid or missing NuGet credentials", error.ToString());
        foreach (var secret in new[] { "synthetic-git", "synthetic-password", "invalid;secret" })
            Assert.DoesNotContain(secret, output.ToString() + error.ToString());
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
