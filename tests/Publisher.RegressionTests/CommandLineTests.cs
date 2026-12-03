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

    [Fact]
    public void Differential_planning_is_visible_but_rejects_apply_and_credential_flags()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-secret");
        Assert.Equal(0, CommandLine.Run(["--help"], output, error));
        Assert.Contains("plan-diff PROFILE TAG ENV", output.ToString());
        output.GetStringBuilder().Clear();
        Assert.Equal(2, CommandLine.Run(["plan-diff", "example", "v0.1", "Staging", "--apply"],
            output, error, input: input));
        Assert.Contains("No --apply", error.ToString());
        Assert.Equal("synthetic-secret", input.ReadLine());
        Assert.DoesNotContain("synthetic-secret", output.ToString() + error.ToString());
    }

    [Fact]
    public void Differential_preparation_is_advertised_but_never_accepts_apply_or_iis_absolution()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run(["--help"], output, error));
        Assert.Contains("prepare-diff PROFILE TAG ENV", output.ToString());
        foreach (var flags in new[] { new[] { "--apply" }, new[] { "--absolve-iis-status" },
            new[] { "--github-token-stdin", "--apply" }, new[] { "--github-token-stdin", "--github-token-stdin" } })
        {
            output.GetStringBuilder().Clear();
            error.GetStringBuilder().Clear();
            using var input = new StringReader("synthetic-secret");
            Assert.Equal(2, CommandLine.Run(new[] { "prepare-diff", "example", "v0.1", "Staging" }
                .Concat(flags).ToArray(), output, error, input: input));
            Assert.Contains("no --apply", error.ToString());
            Assert.Equal("synthetic-secret", input.ReadLine());
            Assert.DoesNotContain("synthetic-secret", output.ToString() + error.ToString());
        }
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
