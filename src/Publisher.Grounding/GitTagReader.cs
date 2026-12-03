using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

public sealed class GitTagReader(string? token = null)
{
    public IO<ImmutableArray<RemoteTagObservation>> Read(RepositoryReference repository) =>
        IO.lift(() => ReadRemote($"https://github.com/{repository.Value}.git", token));

    // Public, credential-free fixture integration; not exposed by the CLI.
    public static ImmutableArray<RemoteTagObservation> ReadLocalRepository(string directory) =>
        ReadRemote(Path.GetFullPath(directory), null);

    private static ImmutableArray<RemoteTagObservation> ReadRemote(string remote, string? token)
    {
        var workspace = Directory.CreateTempSubdirectory("app-publisher-git-");
        try
        {
            var config = Path.Combine(workspace.FullName, "empty-git-config");
            File.WriteAllText(config, "");
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = workspace.FullName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { "ls-remote", "--tags", "--", remote }) start.ArgumentList.Add(arg);
            // Do not inherit Git config/credential helpers, tracing or repository context.
            foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = config;
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GCM_INTERACTIVE"] = "Never";
            start.Environment["GIT_CONFIG_COUNT"] = token is null ? "2" : "3";
            start.Environment["GIT_CONFIG_KEY_0"] = "credential.helper";
            start.Environment["GIT_CONFIG_VALUE_0"] = "";
            start.Environment["GIT_CONFIG_KEY_1"] = "http.followRedirects";
            start.Environment["GIT_CONFIG_VALUE_1"] = "false";
            if (token is not null)
            {
                if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
                    throw new InvalidOperationException("Invalid GitHub credential input.");
                start.Environment["GIT_CONFIG_KEY_2"] = "http.https://github.com/.extraHeader";
                start.Environment["GIT_CONFIG_VALUE_2"] = "Authorization: Basic " +
                    Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Git.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new TimeoutException("Git tag resolution timed out.");
            }
            // Never pass stderr (or process environment) to the operator: authenticated
            // transports and helpers can include credentials in diagnostic text.
            _ = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0) throw new InvalidOperationException($"Git tag resolution failed (exit {process.ExitCode}). Check repository access, credentials and connectivity.");
            return Parse(stdout.GetAwaiter().GetResult());
        }
        finally { workspace.Delete(recursive: true); }
    }

    public static ImmutableArray<RemoteTagObservation> Parse(string output)
    {
        const string prefix = "refs/tags/";
        var direct = new Dictionary<string, string>(StringComparer.Ordinal);
        var peeled = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length != 2 || !parts[1].StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("Malformed Git tag observation.");
            var name = parts[1][prefix.Length..];
            var isPeeled = name.EndsWith("^{}", StringComparison.Ordinal);
            if (isPeeled) name = name[..^3];
            if (string.IsNullOrEmpty(name) || !(isPeeled ? peeled : direct).TryAdd(name, parts[0]))
                throw new InvalidDataException("Duplicate or empty Git tag observation.");
        }
        if (peeled.Keys.Any(key => !direct.ContainsKey(key))) throw new InvalidDataException("Peeled Git tag has no corresponding direct ref.");
        return direct.Select(pair => new RemoteTagObservation(pair.Key, pair.Value, peeled.GetValueOrDefault(pair.Key)))
            .OrderBy(x => x.Name, StringComparer.Ordinal).ToImmutableArray();
    }
}
