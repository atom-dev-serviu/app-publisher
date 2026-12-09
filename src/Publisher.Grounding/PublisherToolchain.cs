using System.Diagnostics;

namespace Publisher.Grounding;

// An explicit, trusted local operator choice. It does not change machine or
// parent-process environment variables and is never inferred from source code.
public sealed class PublisherToolchain
{
    public string? GitExecutable { get; }
    public string? NodeDirectory { get; }

    private PublisherToolchain(string? git, string? node)
    { GitExecutable = git; NodeDirectory = node; }

    public static PublisherToolchain Resolve(string installationRoot, string? gitPath, string? nodePath)
    {
        var git = ResolveExecutable(installationRoot, gitPath, "git-path",
            OperatingSystem.IsWindows() ? "git.exe" : "git");
        var node = ResolveExecutable(installationRoot, nodePath, "node-path",
            OperatingSystem.IsWindows() ? "node.exe" : "node");
        var nodeDirectory = node is null ? null : Path.GetDirectoryName(node)!;
        if (nodeDirectory is not null && !File.Exists(Path.Combine(nodeDirectory,
                OperatingSystem.IsWindows() ? "npm.cmd" : "npm")))
            throw new PublisherOperatorException("Configured node-path must contain both Node and npm (npm.cmd on Windows).",
                "CFG04");
        return new(git, nodeDirectory);
    }

    private static string? ResolveExecutable(string root, string? raw, string key, string name)
    {
        if (raw is null) return null;
        if (string.IsNullOrWhiteSpace(raw) || raw != raw.Trim() ||
            raw.Any(c => char.IsControl(c) || c == '"' || c == Path.PathSeparator) ||
            (Path.IsPathRooted(raw) && !Path.IsPathFullyQualified(raw)))
            throw new PublisherOperatorException($"Invalid {key}: expected an absolute local path or a path relative to the installation root.", "CFG03");
        string path;
        try
        {
            path = Path.GetFullPath(raw, root);
            if (OperatingSystem.IsWindows() && (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'))
                throw new ArgumentException("Expected a local drive path.");
            if (Directory.Exists(path)) path = Path.Combine(path, name);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            throw new PublisherOperatorException($"Invalid {key}: expected a local executable or its containing directory.", "CFG03");
        }
        if (!string.Equals(Path.GetFileName(path), name,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || !File.Exists(path))
            throw new PublisherOperatorException($"Configured {key} does not resolve to an existing {name}. Check the configured directory or executable.", "CFG04");
        return path;
    }

    internal void ConfigureGit(ProcessStartInfo start)
    {
        if (GitExecutable is not null) PrependPath(start, [Path.GetDirectoryName(GitExecutable)!]);
    }

    internal void ConfigureBuild(ProcessStartInfo start)
    {
        var directories = new List<string>();
        if (NodeDirectory is not null) directories.Add(NodeDirectory);
        if (GitExecutable is not null) directories.Add(Path.GetDirectoryName(GitExecutable)!);
        if (directories.Count == 0) return;
        PrependPath(start, directories);
        // A retained MSBuild worker must not silently keep an older PATH.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
    }

    private static void PrependPath(ProcessStartInfo start, IEnumerable<string> directories)
    {
        var inherited = start.Environment.TryGetValue("PATH", out var existing) ? existing : null;
        var comparison = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var paths = directories.Concat((inherited ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            .Distinct(comparison);
        start.Environment["PATH"] = string.Join(Path.PathSeparator.ToString(), paths);
    }
}
