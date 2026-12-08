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
    public void Differential_prepare_rejects_missing_or_implicit_credentials_before_reading_input()
    {
        var cases = new[]
        {
            new[] { "--github-token-stdin" },
            new[] { "--nuget-credentials-stdin", "GitHub" },
            new[] { "--github-gcm", "--nuget-credentials-stdin", "GitHub" },
            new[] { "--github-token-stdin", "--nuget-credentials-stdin", "GitHub", "--apply" },
            new[] { "--github-token-stdin", "--nuget-credentials-stdin", "GitHub",
                "--nuget-credentials-stdin", "github" }
        };
        foreach (var flags in cases)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("synthetic-untouched-secret");
            Assert.Equal(2, CommandLine.Run(
                ["prepare-diff", "demo", "v0.1", "Staging", .. flags],
                output, error, input: input));
            Assert.Equal("synthetic-untouched-secret", input.ReadLine());
            Assert.DoesNotContain("synthetic-untouched-secret", output.ToString() + error.ToString());
        }
    }

    [Fact]
    public void Differential_prepare_reads_repository_then_packages_without_echo()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-repo-token\nfixture-user\ninvalid;package-token\nuntouched");
        Assert.Equal(2, CommandLine.Run(
            ["prepare-diff", "demo", "v0.1", "Staging",
                "--github-token-stdin", "--nuget-credentials-stdin", "GitHub"],
            output, error, input: input));
        Assert.Contains("Missing or invalid explicit GitHub Packages credentials", error.ToString());
        Assert.Equal("untouched", input.ReadLine());
        Assert.DoesNotContain("synthetic-repo-token", output.ToString() + error.ToString());
        Assert.DoesNotContain("invalid;package-token", output.ToString() + error.ToString());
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
    [Theory]
    [InlineData("lab")]
    [InlineData("profile")]
    [InlineData("host")]
    [InlineData("plan")]
    [InlineData("prepare")]
    [InlineData("stage")]
    [InlineData("publish")]
    public void Contradictory_GitHub_auth_modes_fail_before_reading_stdin(string command)
    {
        var args = command switch
        {
            "lab" => new[] { "lab", "bootstrap", "fixture", "example/composition", "v0.1", @"C:\inetpub\fixture", "45100" },
            "profile" => new[] { "profile", "generate", "fixture", "example/composition", "v0.1", "unused.json" },
            "host" => new[] { "host", "check", "fixture", "v0.1", "Staging" },
            "plan" => new[] { "plan", "fixture", "v0.1", "Staging" },
            "prepare" => new[] { "prepare", "fixture", "v0.1", "Staging" },
            "stage" => new[] { "stage", "fixture", "v0.1", "Staging" },
            "publish" => new[] { "publish", "fixture", "v0.1", "Staging", "--absolve-iis-status", "--apply" },
            _ => throw new InvalidOperationException()
        };
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("unused-secret");
        var invocation = args.Concat(["--github-token-stdin", "--github-gcm"]).ToArray();
        Assert.Equal(2, CommandLine.Run(invocation, output, error, input: input));
        Assert.Equal("unused-secret", input.ReadLine());
        Assert.Contains("--github-gcm", error.ToString());
        Assert.DoesNotContain("unused-secret", output.ToString() + error.ToString());
    }

    [Fact]
    public void Gcm_flag_is_recognized_without_reading_a_token()
    {
        var root = Directory.CreateTempSubdirectory("publisher-auth-cli-");
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("unused-secret");
            Assert.Equal(2, CommandLine.Run(["version", "resolve", "unknown", "v0.1", "--github-gcm"],
                output, error, profileDirectory: root.FullName, input: input));
            Assert.Equal("unused-secret", input.ReadLine());
            Assert.DoesNotContain("Unsupported command", error.ToString());
            Assert.DoesNotContain("unused-secret", error.ToString());
        }
        finally { root.Delete(recursive: true); }
    }
    [Fact]
    public void Differential_journal_can_be_inspected_but_cannot_be_mutated_from_the_cli()
    {
        var directory = Path.Combine(Path.GetTempPath(), "publisher-diff-cli-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.Equal(0, CommandLine.Run(["--help"], output, error));
            Assert.Contains("publication diff list", output.ToString());
            Assert.Contains("publication diff status ATTEMPT_ID", output.ToString());
            output.GetStringBuilder().Clear();
            Assert.Equal(0, CommandLine.Run(["publication", "diff", "list"], output, error, profileDirectory: directory));
            Assert.Contains("No recorded differential publication attempts", output.ToString());
            output.GetStringBuilder().Clear();

            using var input = new StringReader("never-read-secret");
            Assert.Equal(2, CommandLine.Run(["publication", "diff", "status", Guid.NewGuid().ToString("D")],
                output, error, profileDirectory: directory, input: input));
            Assert.Contains("not found", error.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("never-read-secret", input.ReadLine());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }


}
