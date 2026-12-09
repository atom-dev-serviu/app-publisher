using Publisher.Hosting;

namespace Publisher.RegressionTests;

public sealed class StandaloneCommandTests
{
    private static string[] Install(string name = "landing") =>
        ["install", name, "v1.0.0.0-preview.1", "Staging",
         "--root", @"D:\Serviu\Publishing", "--first-port", "45100"];

    [Theory]
    [InlineData("atom-dev-serviu/landing-composition")]
    [InlineData("landing-composition/")]
    [InlineData("Landing")]
    [InlineData("-landing")]
    [InlineData("landing--test")]
    [InlineData("landing_composition")]
    [InlineData("")]
    public void Invalid_composition_names_are_rejected_before_credentials(string name)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("untouched-token");
        Assert.Equal(2, CommandLine.Run(Install(name), output, error, input: input));
        Assert.Equal("untouched-token", input.ReadLine());
    }

    [Fact]
    public void Invalid_ambient_credential_flags_are_rejected_without_consuming_input()
    {
        foreach (var options in new[]
        {
            new[] { "--github-gcm" },
            new[] { "--github-token-stdin" },
            new[] { "--nuget-credentials-stdin", "GitHub" },
            new[] { "--apply", "--apply" },
            new[] { "--root", @"D:\Different" },
            new[] { "--reconcile-attempt=invalid" },
            new[] { "--reconcile-ledger", "--apply" },
            new[] { "--reconcile-ledger", "--reconcile-attempt=45e3d958-9343-41de-9a44-cee9b2be3af3" },
            new[] { "--reconcile-attempt=00000000-0000-0000-0000-000000000000" },
            new[] { "--reconcile-attempt=45e3d958-9343-41de-9a44-cee9b2be3af3", "--apply" }
        })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            using var input = new StringReader("untouched-token");
            Assert.Equal(2, CommandLine.Run([.. Install(), .. options], output, error, input: input));
            Assert.Equal("untouched-token", input.ReadLine());
        }
    }

    [Fact]
    public void Invalid_port_rejects_without_fetching_sources()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("untouched-token");
        Assert.Equal(2, CommandLine.Run(["install", "landing", "v1.0.0.0-preview.1", "Staging",
            "--root", @"D:\Serviu\Publishing", "--first-port", "invalid"], output, error, input: input));
        Assert.Equal("untouched-token", input.ReadLine());
    }

    [Fact]
    public void Preview_prompts_only_repository_token()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("\npackage-credential-untouched");
        Assert.Equal(2, CommandLine.Run(Install(), output, error, input: input));
        Assert.Contains("fine-grained PAT is required", error.ToString());
        Assert.Equal("package-credential-untouched", input.ReadLine());
    }

    [Fact]
    public void Apply_requires_separate_repository_and_package_tokens()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var input = new StringReader("synthetic-repository-pat\nfixture-user\n");
        Assert.Equal(2, CommandLine.Run([.. Install(), "--apply"], output, error, input: input));
        Assert.Contains("Missing or invalid explicit GitHub Packages", error.ToString());
        Assert.DoesNotContain("synthetic-repository-pat", error.ToString() + output.ToString());
    }

    [Fact]
    public void One_ephemeral_packages_token_covers_composition_and_owner_source_names()
    {
        using var credentials = new Publisher.Grounding.NuGetBuildCredentials();
        Assert.True(credentials.TryAdd("GitHub", "example-user", "synthetic-package-token"));
        Assert.True(credentials.TryAddAlias("GitHub", "serviu_private"));
        Assert.False(credentials.TryAddAlias("GitHub", "serviu_private"));
        Assert.False(credentials.TryAddAlias("missing", "another"));
        Assert.False(credentials.TryAddAlias("GitHub", "unsafe name"));
    }

    [Fact]
    public void Help_documents_the_internal_command_shape()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, CommandLine.Run(["--help"], output, error));
        Assert.Contains("install NAME TAG ENV [--root PATH]", output.ToString());
        Assert.Contains("--reconcile-attempt=GUID", output.ToString());
        Assert.Contains("init TAG [--root PATH]", output.ToString());
    }
}
