using System.Diagnostics;
using System.Text;

namespace Publisher.Grounding;

internal static class GitCommand
{
    public static string Run(string workingDirectory, string? token, bool allowLocal, params string[] arguments) =>
        Run(workingDirectory, token, allowLocal, useGitCredentialManager: false, arguments);

    public static string Run(string workingDirectory, string? token, bool allowLocal,
        bool useGitCredentialManager, params string[] arguments) =>
        Run(workingDirectory, token, allowLocal, useGitCredentialManager, null, arguments);

    public static string Run(string workingDirectory, string? token, bool allowLocal,
        bool useGitCredentialManager, PublisherToolchain? tools, params string[] arguments)
    {
        if (useGitCredentialManager && token is not null)
            throw new InvalidOperationException("GitHub token and Git Credential Manager authentication are mutually exclusive.");
        if (useGitCredentialManager && (allowLocal ||
            (arguments[0] is "fetch" or "ls-remote") &&
            !arguments.Any(a => a.StartsWith("https://github.com/", StringComparison.Ordinal))))
            throw new InvalidOperationException("Git Credential Manager is restricted to explicit GitHub HTTPS sources.");
        var configDirectory = OwnedWorkspace.Create("app-publisher-git-config-");
        try
        {
            var config = Path.Combine(configDirectory.FullName, "empty-git-config");
            File.WriteAllText(config, "");
            var hooks = Directory.CreateDirectory(Path.Combine(configDirectory.FullName, "hooks"));
            var template = Directory.CreateDirectory(Path.Combine(configDirectory.FullName, "template"));
            var start = new ProcessStartInfo(tools?.GitExecutable ?? "git")
            {
                WorkingDirectory = workingDirectory, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            tools?.ConfigureGit(start);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_TEMPLATE_DIR"] = template.FullName;
            start.Environment.Remove("SSLKEYLOGFILE");
            start.Environment["GIT_CONFIG_GLOBAL"] = config;
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GCM_INTERACTIVE"] = "Never";
            var settings = new List<(string Key, string Value)> {
                ("credential.helper", useGitCredentialManager ? "manager" : ""), ("http.followRedirects", "false"),
                ("core.hooksPath", hooks.FullName), ("protocol.allow", "never"), ("protocol.https.allow", "always"),
                ("protocol.file.allow", allowLocal ? "always" : "never"),
                ("fetch.recurseSubmodules", "false"), ("submodule.recurse", "false"),
                ("http.sslVerify", "true"), ("http.proxySSLVerify", "true")
            };
            if (OperatingSystem.IsWindows()) settings.Add(("core.longpaths", "true"));
            // Local init/checkout/config/rev-parse commands never receive the PAT.
            if (token is not null && arguments[0] is "fetch" or "ls-remote")
            {
                if (allowLocal || string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
                    throw new InvalidOperationException("Invalid Git credential context.");
                if (!arguments.Any(a => a.StartsWith("https://github.com/", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Authenticated Git operation has no allowed GitHub remote.");
                settings.Add(("http.https://github.com/.extraHeader",
                    "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token))));
            }
            start.Environment["GIT_CONFIG_COUNT"] = settings.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < settings.Count; i++)
            {
                start.Environment[$"GIT_CONFIG_KEY_{i}"] = settings[i].Key;
                start.Environment[$"GIT_CONFIG_VALUE_{i}"] = settings[i].Value;
            }

            using var process = StartGit(start);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new PublisherOperatorException($"Git {arguments[0]} timed out after 120 seconds.", "SRC14", OperatorFailureDisposition.FailedWithoutProvisioning);
            }
            var diagnostic = stderr.GetAwaiter().GetResult(); // never print or persist raw stderr
            if (process.ExitCode != 0)
                throw new PublisherOperatorException(DescribeFailure(arguments[0], process.ExitCode, diagnostic,
                    token is not null, useGitCredentialManager), "SRC02", OperatorFailureDisposition.FailedWithoutProvisioning);
            return stdout.GetAwaiter().GetResult();
        }
        finally { OwnedWorkspace.Delete(configDirectory); }
    }

    private static Process StartGit(ProcessStartInfo start)
    {
        try { return Process.Start(start) ?? throw new InvalidOperationException("Unable to start Git."); }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new PublisherOperatorException(
                e.NativeErrorCode is 2 or 3
                    ? "Git was not found. Install Git or configure git-path in .publisher/config.yaml (or --git-path)."
                    : $"Git could not start (system error {e.NativeErrorCode}). Verify its executable and permissions.",
                "SRC01", OperatorFailureDisposition.FailedWithoutProvisioning);
        }
    }

    // Classify known failures without echoing Git stderr. Git or a credential helper
    // may repeat a remote URL, username or secret in its diagnostic output.
    internal static string DescribeFailure(string operation, int exitCode, string diagnostic,
        bool hasToken, bool useGitCredentialManager)
    {
        var prefix = $"Git {operation} failed (exit {exitCode}). ";
        bool Has(string phrase) => diagnostic.Contains(phrase, StringComparison.OrdinalIgnoreCase);
        if (Has("credential-manager") && (Has("not a git command") || Has("not found")))
            return prefix + "Git Credential Manager is not installed or available on PATH.";
        if (Has("could not read Username") || Has("terminal prompts disabled"))
            return prefix + (hasToken
                ? "GitHub did not accept the supplied token authentication."
                : useGitCredentialManager
                    ? "No usable cached GitHub credential in Git Credential Manager (interactive login is disabled)."
                    : "No Git credentials available under isolated configuration. Use --github-gcm or --github-token-stdin.");
        if (Has("authentication failed") || Has("HTTP 401") || Has("HTTP 403") ||
            Has("repository not found") || Has("access denied"))
            return prefix + (hasToken
                ? "GitHub rejected the supplied token or the token cannot access this repository."
                : useGitCredentialManager
                    ? "Git Credential Manager authentication was rejected or lacks repository access."
                    : "GitHub requires authentication. Use --github-gcm or --github-token-stdin.");
        if (Has("SSL certificate problem") || Has("schannel:") || Has("certificate verify failed"))
            return prefix + "TLS certificate validation failed; check the Windows/Git certificate configuration.";
        if (Has("redirect") || Has("moved permanently"))
            return prefix + "GitHub remote redirect rejected by the isolated source policy.";
        return prefix + "Check GitHub access, repository state and connectivity (raw Git diagnostics are withheld).";
    }
}
