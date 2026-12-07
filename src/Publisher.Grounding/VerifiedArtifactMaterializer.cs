using System.Security.Cryptography;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// One process-local, initially empty destination. Ownership is never inferred
// from names alone or reconstructed after a crash. No recursive target deletion.
internal sealed class VerifiedArtifactMaterializer
{
    private readonly string source;
    private readonly string destination;
    private readonly ArtifactManifest manifest;
    private readonly Dictionary<string, ArtifactFile> createdFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Generic.HashSet<string> createdDirectories = new(StringComparer.OrdinalIgnoreCase);
    private bool attempted;

    public VerifiedArtifactMaterializer(string source, string destination, ArtifactManifest manifest)
    {
        this.source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        this.destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        this.manifest = manifest;
        if (Overlaps(this.source, this.destination))
            throw new IOException("Artifact and destination paths overlap.");
    }

    public void Preflight()
    {
        RequireUnlinkedDirectory(source);
        RequireUnlinkedDirectory(destination);
        if (Directory.EnumerateFileSystemEntries(destination).Any())
            throw new IOException("Initial destination is not empty.");
        // Includes every file; unexpected source files are not copied.
        VerifyTree(source, manifest.Files, null);
    }

    public void Copy()
    {
        if (attempted) throw new InvalidOperationException("Materialization cannot be repeated in the same attempt.");
        Preflight();
        attempted = true;
        foreach (var file in manifest.Files)
        {
            var from = Confined(source, file.RelativePath);
            var to = Confined(destination, file.RelativePath);
            RequireUnlinkedDirectory(Path.GetDirectoryName(from)!);
            RequireRegularFile(from);
            string parent = destination;
            foreach (var component in file.RelativePath.Split('/').SkipLast(1))
            {
                parent = Path.Combine(parent, component);
                if (!createdDirectories.Contains(parent))
                {
                    if (Directory.Exists(parent) || File.Exists(parent))
                        throw new IOException("Unexpected destination directory appeared during copy.");
                    Directory.CreateDirectory(parent);
                    createdDirectories.Add(parent);
                }
                RequireUnlinkedDirectory(parent);
            }

            using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                createdFiles.Add(to, file);
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            RequireDigest(to, file);
        }
        VerifyInstalled();
    }

    public void VerifyInstalled() => VerifyTree(destination, manifest.Files, createdDirectories);

    // After the explicit owner handoff, the one environment settings file is
    // no longer Publisher-owned content. Check identity/presence/type only;
    // never open, read, hash or print its effective values.
    public void VerifyAfterConfiguration(DeploymentEnvironment environment, bool allowWebConfigHandoff = false)
    {
        string name = $"appsettings.{environment.Value}.json";
        if (!manifest.Files.Any(f => f.RelativePath == name))
            throw new IOException("The accepted artifact lacks its environment configuration template.");
        VerifyTree(destination, manifest.Files, createdDirectories, name, allowWebConfigHandoff ? "web.config" : null);
    }

    // Validate the whole current tree before deleting anything. A partial or
    // changed file, foreign entry, link or missing owned entry makes recovery uncertain.
    public void ValidateRecovery()
    {
        RequireUnlinkedDirectory(destination);
        var files = createdFiles.Values.ToArray();
        VerifyTree(destination, files, createdDirectories);
    }

    public void Recover()
    {
        ValidateRecovery();
        foreach (var (path, file) in createdFiles)
        {
            RequireUnlinkedDirectory(Path.GetDirectoryName(path)!);
            RequireDigest(path, file);
            File.Delete(path);
        }
        foreach (var path in createdDirectories.OrderByDescending(p => p.Length))
        {
            RequireUnlinkedDirectory(path);
            Directory.Delete(path, recursive: false);
        }
        RequireUnlinkedDirectory(destination);
        if (Directory.EnumerateFileSystemEntries(destination).Any())
            throw new IOException("Initial destination recovery could not be verified.");
    }

    private static void VerifyTree(string root, IEnumerable<ArtifactFile> expected, System.Collections.Generic.HashSet<string>? directories, string? ownerManagedFile = null, string? secondOwnerManagedFile = null)
    {
        RequireUnlinkedDirectory(root);
        var files = expected.ToDictionary(f => Confined(root, f.RelativePath), StringComparer.OrdinalIgnoreCase);
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenDirectories = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(string directory)
        {
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked materialization entry is unsupported.");
                if (entry is DirectoryInfo child)
                {
                    if (directories is not null && !directories.Contains(child.FullName))
                        throw new IOException("Unexpected directory in materialized destination.");
                    seenDirectories.Add(child.FullName);
                    Walk(child.FullName);
                    continue;
                }
                if (!files.TryGetValue(entry.FullName, out var expectedFile) || !seen.Add(entry.FullName))
                    throw new IOException("Unexpected file in materialized tree.");
                if ((ownerManagedFile is not null && expectedFile.RelativePath == ownerManagedFile) ||
                    (secondOwnerManagedFile is not null && expectedFile.RelativePath == secondOwnerManagedFile))
                    RequireRegularFile(entry.FullName);
                else RequireDigest(entry.FullName, expectedFile);
            }
        }
        Walk(root);
        if (seen.Count != files.Count || (directories is not null && !seenDirectories.SetEquals(directories)))
            throw new IOException("Materialization evidence is incomplete.");
    }

    private static void RequireDigest(string path, ArtifactFile file)
    {
        RequireRegularFile(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != file.Length || !Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Artifact content differs from its accepted manifest.");
    }

    private static void RequireRegularFile(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new IOException("Expected an ordinary unlinked artifact file.");
    }

    internal static void RequireUnlinkedDirectory(string path)
    {
        for (DirectoryInfo? current = new(path); current is not null; current = current.Parent)
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Materialization directory is missing or linked.");
    }

    internal static bool Overlaps(string a, string b)
    {
        string x = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a));
        string y = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b));
        return x.Equals(y, StringComparison.OrdinalIgnoreCase) ||
            x.StartsWith(y + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            y.StartsWith(x + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Confined(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Artifact path escapes its intended directory.");
        return path;
    }
}
