using System.Diagnostics;
using System.Text;

namespace Publisher.Grounding;

internal static class GitCommand
{
    public static string Run(string workingDirectory, string? token, bool allowLocal, params string[] arguments)
    {
        var configDirectory = Directory.CreateTempSubdirectory("app-publisher-git-config-");
        try
        {
            var config = Path.Combine(configDirectory.FullName, "empty-git-config");
            File.WriteAllText(config, "");
            var hooks = Directory.CreateDirectory(Path.Combine(configDirectory.FullName, "hooks"));
            var template = Directory.CreateDirectory(Path.Combine(configDirectory.FullName, "template"));
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = workingDirectory, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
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
                ("credential.helper", ""), ("http.followRedirects", "false"),
                ("core.hooksPath", hooks.FullName), ("protocol.allow", "never"), ("protocol.https.allow", "always"),
                ("protocol.file.allow", allowLocal ? "always" : "never"),
                ("fetch.recurseSubmodules", "false"), ("submodule.recurse", "false"),
                ("http.sslVerify", "true"), ("http.proxySSLVerify", "true")
            };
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

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Git.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new TimeoutException($"Git {arguments[0]} timed out.");
            }
            _ = stderr.GetAwaiter().GetResult(); // never expose authenticated diagnostics
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Git {arguments[0]} failed (exit {process.ExitCode}). Check access, repository state and connectivity.");
            return stdout.GetAwaiter().GetResult();
        }
        finally { OwnedWorkspace.Delete(configDirectory); }
    }
}
