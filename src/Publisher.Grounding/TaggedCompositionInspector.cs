using System.Collections.Immutable;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Isolated read-only inspection of a verified source version. The entire
// temporary checkout is owned and removed; no build or deployment occurs.
public sealed class TaggedCompositionInspector(string? token = null, bool useGitCredentialManager = false,
    PublisherToolchain? tools = null)
{
    public IO<VerifiedCompositionObservation> Inspect(ResolvedPublicationTag version) =>
        IO.lift(() => InspectCore(version, r => $"https://github.com/{r.Value}.git", token, false, useGitCredentialManager, tools));

    // Deterministic public test fixture. No production CLI accepts local remote overrides.
    public static VerifiedCompositionObservation InspectFixture(ResolvedPublicationTag version,
        IReadOnlyDictionary<string, string> repositories) =>
        InspectCore(version, r => Path.GetFullPath(repositories[r.Value]), null, true, false);

    internal sealed record OwnedCheckout(SourceWorkspaceDrive Lease, string SourceDirectory, VerifiedCompositionObservation Observation, string? ConfigurationJson)
    {
        public DirectoryInfo Workspace => Lease.Directory;
    }

    public IO<VerifiedConfigurationDeclaration> ReadConfigurationDeclaration(ResolvedPublicationTag version) =>
        IO.lift(() => ReadConfiguration(Acquire(version)));

    internal static VerifiedConfigurationDeclaration ReadConfiguration(OwnedCheckout checkout)
    {
        try
        {
            if (checkout.ConfigurationJson is null)
                throw new InvalidDataException("The verified source has no publication-configuration.json declaration.");
            return new VerifiedConfigurationDeclaration(checkout.Observation,
                OperationalConfigurationFile.Parse(checkout.ConfigurationJson));
        }
        finally { checkout.Lease.Delete(); }
    }

    internal OwnedCheckout Acquire(ResolvedPublicationTag version) =>
        AcquireCore(version, r => $"https://github.com/{r.Value}.git", token, false, useGitCredentialManager, tools);

    internal static OwnedCheckout AcquireFixture(ResolvedPublicationTag version, IReadOnlyDictionary<string, string> repositories) =>
        AcquireCore(version, r => Path.GetFullPath(repositories[r.Value]), null, true, false);

    private static VerifiedCompositionObservation InspectCore(ResolvedPublicationTag version,
        Func<RepositoryReference, string> remote, string? token, bool allowLocal, bool useGitCredentialManager, PublisherToolchain? tools = null)
    {
        var checkout = AcquireCore(version, remote, token, allowLocal, useGitCredentialManager, tools);
        try { return checkout.Observation; }
        finally { checkout.Lease.Delete(); }
    }

    private static OwnedCheckout AcquireCore(ResolvedPublicationTag version,
        Func<RepositoryReference, string> remote, string? token, bool allowLocal, bool useGitCredentialManager, PublisherToolchain? tools = null)
    {
        var lease = SourceWorkspaceDrive.Create();
        var workspace = lease.Directory;
        try
        {
            string Git(string dir, params string[] args) => GitCommand.Run(dir, token, allowLocal, useGitCredentialManager, tools, args);
            ImmutableArray<RemoteTagObservation> Tags(RepositoryReference r) =>
                GitTagReader.Parse(Git(workspace.FullName, "ls-remote", "--tags", "--", remote(r)));

            // Recheck latest and exact direct + peeled object immediately before checkout.
            var observed = Require(ResolvedPublicationTag.Transform(new(version.Repository, version.Tag, Tags(version.Repository))));
            if (observed != version) throw Invalid("Composition tag moved since resolution.");
            var root = Directory.CreateDirectory(Path.Combine(workspace.FullName, "source")).FullName;
            Git(root, "init", "--quiet");
            Git(root, "fetch", "--quiet", "--depth=1", "--no-tags", "--no-recurse-submodules", "--",
                remote(version.Repository), "refs/tags/" + version.Tag.Value);
            var rootTag = Git(root, "rev-parse", "--verify", "FETCH_HEAD").Trim();
            var rootCommit = Git(root, "rev-parse", "--verify", "FETCH_HEAD^{commit}").Trim();
            if (rootTag != version.TagObject.Value || rootCommit != version.TargetObject.Value)
                throw Invalid("Composition tag changed or did not resolve to the selected commit.");
            Git(root, "checkout", "--quiet", "--detach", rootCommit);
            if (Git(root, "rev-parse", "HEAD").Trim() != rootCommit) throw Invalid("Root checkout verification failed.");

            RequireMaterialized(root, Git);
            var owner = version.Repository.Value.Split('/')[0];
            var links = ImmutableArray.CreateBuilder<GitlinkObservation>();
            var direct = new Dictionary<string, (RepositoryReference Repository, string Commit)>(StringComparer.Ordinal);
            void CheckoutChildren(string parent, string prefix, int depth)
            {
                if (depth > 16) throw Invalid("Gitlink nesting exceeds the supported safety limit.");
                var pins = ReadLinks(parent, Git);
                foreach (var pin in pins)
                {
                    if (links.Count >= 256) throw Invalid("Gitlink count exceeds the supported safety limit.");
                    var path = Require(RepositoryRelativePath.Transform(new(pin.Path))).Value;
                    var fullRelative = prefix.Length == 0 ? path : prefix + "/" + path;
                    var repository = ParseRepository(pin.Url);
                    if (repository.Value.Split('/')[0] != owner)
                        throw Invalid("Gitlink repository falls outside the authorized GitHub owner boundary.");
                    var expected = Require(GitObjectReference.Transform(new(pin.Commit))).Value;
                    var child = Path.GetFullPath(Path.Combine(parent, path.Replace('/', Path.DirectorySeparatorChar)));
                    RequireConfined(parent, child);
                    Directory.CreateDirectory(child);
                    if (Directory.EnumerateFileSystemEntries(child).Any())
                        throw Invalid("Gitlink destination is not empty.");
                    Git(child, "init", "--quiet");
                    Git(child, "fetch", "--quiet", "--depth=1", "--no-tags", "--no-recurse-submodules", "--",
                        remote(repository), expected);
                    var commit = Git(child, "rev-parse", "--verify", "FETCH_HEAD^{commit}").Trim();
                    if (commit != expected) throw Invalid("Gitlink fetch returned a different commit.");
                    Git(child, "checkout", "--quiet", "--detach", expected);
                    var actual = Git(child, "rev-parse", "HEAD").Trim();
                    if (actual != expected) throw Invalid("Gitlink checkout returned a different commit.");
                    RequireMaterialized(child, Git);
                    links.Add(new GitlinkObservation(fullRelative, repository.Value, expected, actual, depth == 1));
                    if (depth == 1 && !direct.TryAdd(path, (repository, expected))) throw Invalid("Duplicate direct gitlink.");
                    CheckoutChildren(child, fullRelative, depth + 1);
                }
            }
            CheckoutChildren(root, "", 1);

            var topology = new AppHostInspector().Inspect(Require(LocalSourceDirectory.Transform(new(root)))).Run();
            var manifestPath = Path.Combine(root, "publication-tags.json");
            RequireConfined(root, manifestPath);
            var manifest = ReadManifest(manifestPath);
            var participantTags = ImmutableArray.CreateBuilder<ParticipantTagObservation>();
            foreach (var (path, tagValue) in manifest)
            {
                if (!direct.TryGetValue(path, out var participant))
                    throw Invalid("Participant tag declaration does not reference a direct gitlink.");
                var tag = Require(GitTagReference.Transform(new(tagValue)));
                var found = Tags(participant.Repository).Where(t => t.Name == tag.Value).ToArray();
                if (found.Length != 1) throw Invalid("Specified participant tag is missing or ambiguous: " + path);
                participantTags.Add(new ParticipantTagObservation(path, tag.Value, found[0].ObjectId,
                    found[0].PeeledObjectId ?? found[0].ObjectId));
            }
            // Capture the optional source-owner contract from the verified Git
            // object before any target build code runs, not from a mutable checkout.
            const string contractPath = "publication-configuration.json";
            string? configuration = null;
            var contractEntry = Git(root, "ls-tree", rootCommit, "--", contractPath).Trim();
            if (contractEntry.Length != 0)
            {
                var tab = contractEntry.IndexOf('\t');
                var metadata = tab < 0 ? [] : contractEntry[..tab].Split(' ');
                if (metadata.Length != 3 || metadata[0] != "100644" || metadata[1] != "blob" ||
                    contractEntry[(tab + 1)..] != contractPath ||
                    !long.TryParse(Git(root, "cat-file", "-s", metadata[2]).Trim(), out long size) || size > 1024 * 1024)
                    throw Invalid("Invalid versioned operational configuration contract.");
                configuration = Git(root, "cat-file", "blob", metadata[2]);
            }
            return new OwnedCheckout(lease, root,
                new VerifiedCompositionObservation(rootTag, rootCommit, topology, links.ToImmutable(), participantTags.ToImmutable()),
                configuration);
        }
        catch (PublisherOperatorException failure) when (failure.Code is "SRC11" or "SRC12")
        {
            var warning = "";
            try { lease.ReleaseMapping(); } catch { warning = " Virtual mapping release could not be verified."; }
            throw new PublisherOperatorException(failure.Message + " Retained physical workspace: " + lease.PhysicalPath + "." + warning,
                failure.Code, failure.Disposition);
        }
        catch
        {
            try { lease.Delete(); } catch { /* never mask the original source failure */ }
            throw;
        }
    }

    internal static void RequireMaterialized(string directory, Func<string, string[], string> git)
    {
        // Ignore gitlinks here: each nested repository is independently checked
        // immediately after checkout. Do not accept an incomplete working tree.
        var deleted = git(directory, ["ls-files", "--deleted", "-z"]);
        var changed = git(directory, ["diff", "--name-only", "-z", "--ignore-submodules=all", "HEAD", "--"]);
        if (deleted.Length == 0 && changed.Length == 0) return;
        var missing = deleted.Length != 0;
        var entries = (missing ? deleted : changed).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        // File names come from untrusted source trees. Bound and allowlist
        // their presentation; never echo arbitrary Git output.
        var paths = entries.Where(p => p.Length is > 0 and <= 512 &&
            p.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '\\' or '.' or '-' or '_' or ' ') &&
            !new[] { "github_pat_", "ghp_", "ghs_", "gho_", "ghu_", "ghr_", "password", "secret", "token" }
                .Any(marker => p.Contains(marker, StringComparison.OrdinalIgnoreCase))).Take(12).ToArray();
        throw new PublisherOperatorException($"Pinned checkout has {entries.Length} {(missing ? "missing" : "modified")} tracked paths." +
            (paths.Length == 0 ? "" : " Paths (bounded): " + string.Join(", ", paths) + ".") +
            " Check Windows path materialization; no preparation is authorized.", missing ? "SRC11" : "SRC12",
            OperatorFailureDisposition.FailedWithoutProvisioning);
    }

    private sealed record Link(string Path, string Url, string Commit);
    private static IReadOnlyList<Link> ReadLinks(string directory, Func<string, string[], string> git)
    {
        var pins = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in git(directory, ["ls-tree", "-r", "-z", "HEAD"]).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            if (tab < 0) throw Invalid("Malformed Git tree observation.");
            var metadata = entry[..tab].Split(' ');
            if (metadata.Length != 3) throw Invalid("Malformed Git tree entry.");
            if (metadata[0] == "160000")
            {
                if (metadata[1] != "commit" || !pins.TryAdd(entry[(tab + 1)..], metadata[2]))
                    throw Invalid("Invalid gitlink tree entry.");
            }
        }
        var config = Path.Combine(directory, ".gitmodules");
        if (!File.Exists(config))
            return pins.Count == 0 ? [] : throw Invalid("Gitlinks lack .gitmodules declarations.");
        RequireConfined(directory, config);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in git(directory, ["config", "--no-includes", "--null", "--file", config, "--list"]).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = entry.IndexOf('\n');
            if (separator < 0 || !fields.TryAdd(entry[..separator], entry[(separator + 1)..]))
                throw Invalid("Ambiguous .gitmodules configuration.");
        }
        var result = new List<Link>();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields.Where(k => k.Key.StartsWith("submodule.", StringComparison.Ordinal) && k.Key.EndsWith(".path", StringComparison.Ordinal)))
        {
            var key = field.Key[..^5];
            if (!seen.Add(field.Value) || !pins.TryGetValue(field.Value, out var commit) ||
                !fields.TryGetValue(key + ".url", out var url))
                throw Invalid("Gitlink and .gitmodules declarations disagree.");
            result.Add(new Link(field.Value, url, commit));
        }
        if (result.Count != pins.Count) throw Invalid("Gitlink declarations are incomplete.");
        return result.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray();
    }

    private static RepositoryReference ParseRepository(string url)
    {
        const string prefix = "https://github.com/";
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw Invalid("Only explicit GitHub HTTPS gitlink sources are supported.");
        var value = url[prefix.Length..];
        if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) value = value[..^4];
        return Require(RepositoryReference.Transform(new(value)));
    }

    private static Dictionary<string, string> ReadManifest(string path)
    {
        if (!File.Exists(path)) throw Invalid("Missing versioned publication-tags.json participant tag declarations.");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var properties = json.RootElement.EnumerateObject().ToArray();
        if (properties.Length != 1 || properties[0].Name != "participants" || properties[0].Value.ValueKind != JsonValueKind.Object)
            throw Invalid("Invalid participant tag manifest.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in properties[0].Value.EnumerateObject())
        {
            var key = Require(RepositoryRelativePath.Transform(new(item.Name))).Value;
            if (item.Value.ValueKind != JsonValueKind.String || !result.TryAdd(key, item.Value.GetString()!))
                throw Invalid("Invalid or duplicate participant tag declaration.");
        }
        return result;
    }

    private static T Require<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw Invalid(e.ToString()));
    private static InvalidDataException Invalid(string message) => new(message);
    private static void RequireConfined(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw Invalid("Source path escapes its checkout.");
        var current = root;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw Invalid("Linked source paths are unsupported.");
        }
    }
}
