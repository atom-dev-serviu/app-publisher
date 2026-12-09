using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

public sealed class GitTagReader(string? token = null, bool useGitCredentialManager = false,
    PublisherToolchain? tools = null)
{
    public IO<ImmutableArray<RemoteTagObservation>> Read(RepositoryReference repository) =>
        IO.lift(() => ReadRemote($"https://github.com/{repository.Value}.git", token, useGitCredentialManager, tools));

    // Public, credential-free fixture integration; not exposed by the CLI.
    public static ImmutableArray<RemoteTagObservation> ReadLocalRepository(string directory) =>
        ReadRemote(Path.GetFullPath(directory), null, false);

    private static ImmutableArray<RemoteTagObservation> ReadRemote(string remote, string? token, bool useGitCredentialManager, PublisherToolchain? tools = null)
    {
        var workspace = OwnedWorkspace.Create("app-publisher-git-");
        try
        {
            return Parse(GitCommand.Run(workspace.FullName, token, !remote.StartsWith("https://", StringComparison.Ordinal),
                useGitCredentialManager, tools, "ls-remote", "--tags", "--", remote));
        }
        finally { OwnedWorkspace.Delete(workspace); }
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
