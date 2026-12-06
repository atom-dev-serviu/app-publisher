using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class GitCredentialManagerTests
{
    [Fact]
    public void Git_credential_manager_is_opt_in_and_has_no_stored_token()
    {
        var workspace = Directory.CreateTempSubdirectory("publisher-gcm-");
        try
        {
            var selected = GitCommand.Run(workspace.FullName, null, false, true,
                "config", "--get", "credential.helper").Trim();
            Assert.Equal("manager", selected);
            Assert.Throws<InvalidOperationException>(() =>
                GitCommand.Run(workspace.FullName, "synthetic-token", false, true,
                    "config", "--get", "credential.helper"));
            Assert.Throws<InvalidOperationException>(() =>
                GitCommand.Run(workspace.FullName, null, true, true,
                    "config", "--get", "credential.helper"));
        }
        finally { workspace.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("fatal: could not read Username for 'https://github.com': terminal prompts disabled",
        false, false, "No Git credentials available")]
    [InlineData("fatal: could not read Username for 'https://github.com': terminal prompts disabled",
        false, true, "No usable cached GitHub credential")]
    [InlineData("fatal: Authentication failed for 'https://github.com/owner/repo.git'",
        true, false, "GitHub rejected the supplied token")]
    [InlineData("fatal: git: 'credential-manager' is not a git command",
        false, true, "Git Credential Manager is not installed")]
    [InlineData("fatal: SSL certificate problem: unknown issuer",
        false, true, "TLS certificate validation failed")]
    public void Git_failure_classification_never_reprints_secret_diagnostics(string diagnostic,
        bool hasToken, bool useGcm, string expected)
    {
        const string secret = "synthetic-secret-do-not-echo";
        var message = GitCommand.DescribeFailure("ls-remote", 128, diagnostic + secret, hasToken, useGcm);
        Assert.Contains(expected, message);
        Assert.DoesNotContain(secret, message);
        Assert.DoesNotContain("owner/repo", message);
    }
}
