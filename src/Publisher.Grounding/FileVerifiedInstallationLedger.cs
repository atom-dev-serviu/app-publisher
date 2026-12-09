using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Publisher.Grounding;

// Storage projection only: the verified installation is not inferred from an
// attempt and the ledger is not a substitute for observing live IIS health.
// All entries are immutable, bounded and linked by hashes of exact file bytes.
internal sealed record VerifiedInstallationEntry(
    string Site, string Repository, string Version, string Commit,
    string Directory, string Pool, int Port, string Scheme);

internal sealed record VerifiedInstallationSnapshot(
    string? HeadId, string? HeadSha256, IReadOnlyDictionary<string, VerifiedInstallationEntry> Participants);

internal static class FileVerifiedInstallationLedger
{
    private static readonly Regex NodeName = new(
        @"^[0-9]{8}T[0-9]{6}Z-[a-f0-9]{32}\.current-state\.json$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private const long MaximumNodeBytes = 1_048_576;

    // Fails closed on unknown entries, gaps, forks, malformed JSON or a broken
    // hash chain. Caller must hold the Standalone journal's exclusive root lock.
    public static VerifiedInstallationSnapshot Read(string deploymentRoot)
    {
        var folder = Path.Combine(deploymentRoot, ".publisher", "states");
        PrivateJournalDirectory.Ensure(folder, create: false);
        if (!Directory.Exists(folder))
            return new VerifiedInstallationSnapshot(null, null,
                new Dictionary<string, VerifiedInstallationEntry>(StringComparer.OrdinalIgnoreCase));
        var files = Directory.EnumerateFileSystemEntries(folder).ToArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            if (!NodeName.IsMatch(name) || !names.Add(name) || !File.Exists(path) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                new FileInfo(path).Length > MaximumNodeBytes)
                throw new InvalidDataException("Unrecognized or unsafe installation state entry.");
        }
        var entries = new Dictionary<string, VerifiedInstallationEntry>(StringComparer.OrdinalIgnoreCase);
        string? priorId = null, priorHash = null;
        foreach (var path in files.OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            var bytes = File.ReadAllBytes(path);
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 6 ||
                root.GetProperty("schemaVersion").GetInt32() != 1)
                throw new InvalidDataException("Invalid installation state schema.");
            var id = root.GetProperty("id").GetString() ?? "";
            var at = root.GetProperty("at").GetString() ?? "";
            var name = Path.GetFileName(path);
            if (!Guid.TryParseExact(id, "N", out _) ||
                name != at + "-" + id + ".current-state.json" ||
                !DateTimeOffset.TryParseExact(at, "yyyyMMdd'T'HHmmss'Z'",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out _))
                throw new InvalidDataException("Invalid installation state identity.");
            var previous = root.GetProperty("previous");
            if (priorId is null)
            {
                if (previous.ValueKind != JsonValueKind.Null)
                    throw new InvalidDataException("First installation state requires a null predecessor.");
            }
            else if (previous.ValueKind != JsonValueKind.Object ||
                     previous.GetProperty("id").GetString() != priorId ||
                     previous.GetProperty("sha256").GetString() != priorHash)
                throw new InvalidDataException("Installation state predecessor hash does not match.");
            var source = root.GetProperty("source");
            if (source.ValueKind != JsonValueKind.Object ||
                string.IsNullOrWhiteSpace(source.GetProperty("composition").GetString()) ||
                string.IsNullOrWhiteSpace(source.GetProperty("tag").GetString()) ||
                source.GetProperty("commit").GetString() is not { Length: 40 })
                throw new InvalidDataException("Installation state source evidence missing.");
            var changes = root.GetProperty("changes");
            if (changes.ValueKind != JsonValueKind.Array || changes.GetArrayLength() is 0 or > 256)
                throw new InvalidDataException("Installation state needs a bounded nonempty delta.");
            foreach (var change in changes.EnumerateArray())
            {
                var operation = change.GetProperty("operation").GetString();
                if (operation is not ("Install" or "Baseline" or "Reconciled"))
                    throw new InvalidDataException("Unsupported installation transition.");
                var entry = new VerifiedInstallationEntry(
                    change.GetProperty("site").GetString()!,
                    change.GetProperty("repository").GetString()!,
                    change.GetProperty("version").GetString()!,
                    change.GetProperty("commit").GetString()!,
                    change.GetProperty("directory").GetString()!,
                    change.GetProperty("pool").GetString()!,
                    change.GetProperty("port").GetInt32(),
                    change.GetProperty("scheme").GetString()!);
                Validate(entry);
                if (!entries.TryAdd(entry.Site, entry))
                    throw new InvalidDataException("Installation state repeats an already verified site.");
            }
            priorId = id;
            priorHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }
        return new VerifiedInstallationSnapshot(priorId, priorHash, entries);
    }

    // Only call after the actual source, manifest, dedicated IIS resources,
    // final runtime health and journal success have been checked. This method
    // does not grant itself authority to claim that verification occurred.
    public static VerifiedInstallationSnapshot Append(string deploymentRoot,
        string composition, string tag, string commit,
        IReadOnlyList<VerifiedInstallationEntry> delta, bool baseline = false, bool reconciled = false)
    {
        if (delta.Count is 0 or > 256 || string.IsNullOrWhiteSpace(composition) ||
            string.IsNullOrWhiteSpace(tag) || commit.Length != 40)
            throw new ArgumentException("Incomplete verified installation transition.");
        foreach (var entry in delta) Validate(entry);
        var old = Read(deploymentRoot);
        if (delta.GroupBy(x => x.Site, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1) ||
            delta.Any(x => old.Participants.ContainsKey(x.Site)))
            throw new InvalidDataException("Installation transition overlaps an existing verified participant.");
        if (baseline && reconciled)
            throw new ArgumentException("Baseline and reconciliation are distinct state transitions.");
        if (baseline && old.HeadId is not null)
            throw new InvalidDataException("A baseline may only establish an empty ledger.");
        var publisher = Path.Combine(deploymentRoot, ".publisher");
        PrivateJournalDirectory.Ensure(publisher, create: true);
        var folder = Path.Combine(publisher, "states");
        PrivateJournalDirectory.Ensure(folder, create: true);
        var id = Guid.NewGuid().ToString("N");
        // Unique timestamps are also logical ordering keys. A rapid second
        // append must not sort before its predecessor by random GUID.
        var stamp = DateTimeOffset.UtcNow;
        var preceding = Directory.EnumerateFiles(folder, "*.current-state.json")
            .Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).LastOrDefault();
        if (preceding is not null)
        {
            var previousStamp = DateTimeOffset.ParseExact(preceding[..16],
                "yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal);
            if (stamp <= previousStamp.AddSeconds(1))
                stamp = previousStamp.AddSeconds(1);
        }
        var at = stamp.ToString("yyyyMMdd'T'HHmmss'Z'",
            System.Globalization.CultureInfo.InvariantCulture);
        var filename = at + "-" + id + ".current-state.json";
        var temp = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        var target = Path.Combine(folder, filename);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    json.WriteStartObject();
                    json.WriteNumber("schemaVersion", 1);
                    json.WriteString("id", id);
                    json.WriteString("at", at);
                    if (old.HeadId is null) json.WriteNull("previous");
                    else
                    {
                        json.WriteStartObject("previous");
                        json.WriteString("id", old.HeadId);
                        json.WriteString("sha256", old.HeadSha256);
                        json.WriteEndObject();
                    }
                    json.WriteStartObject("source");
                    json.WriteString("composition", composition);
                    json.WriteString("tag", tag);
                    json.WriteString("commit", commit);
                    json.WriteEndObject();
                    json.WriteStartArray("changes");
                    foreach (var entry in delta.OrderBy(e => e.Site, StringComparer.OrdinalIgnoreCase))
                    {
                        json.WriteStartObject();
                        json.WriteString("operation", reconciled ? "Reconciled" : baseline ? "Baseline" : "Install");
                        json.WriteString("site", entry.Site);
                        json.WriteString("repository", entry.Repository);
                        json.WriteString("version", entry.Version);
                        json.WriteString("commit", entry.Commit);
                        json.WriteString("directory", entry.Directory);
                        json.WriteString("pool", entry.Pool);
                        json.WriteNumber("port", entry.Port);
                        json.WriteString("scheme", entry.Scheme);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                    json.Flush();
                }
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target);
            return Read(deploymentRoot);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // Caller holds the root lock and has just verified each supplied target
    // against live IIS, its successful origin journal and pinned source.
    // Record current evidence, never reconstruct fictional past installations.
    internal static int ReconcileMissing(string root, string composition, string tag, string commit,
        IReadOnlyList<VerifiedInstallationEntry> verified)
    {
        var ledger = Read(root);
        if (verified.Count is 0 or > 256 ||
            verified.Select(x => x.Site).Distinct(StringComparer.OrdinalIgnoreCase).Count() != verified.Count)
            throw new InvalidDataException("Reconciliation requires unique verified participants.");
        foreach (var entry in verified)
        {
            Validate(entry);
            if (ledger.Participants.TryGetValue(entry.Site, out var recorded) && recorded != entry)
                throw new PublisherOperatorException($"Ledger entry for {entry.Site} contradicts the current verified target. No records were changed.", "LED02");
        }
        var missing = verified.Where(e => !ledger.Participants.ContainsKey(e.Site)).ToArray();
        // Do not introduce a contradictory resource assignment even when the
        // conflicting historical participant is outside the requested composition.
        foreach (var entry in missing)
            if (ledger.Participants.Values.Concat(missing.Where(x => x.Site != entry.Site)).Any(old =>
                old.Port == entry.Port ||
                old.Pool.Equals(entry.Pool, StringComparison.OrdinalIgnoreCase) ||
                VerifiedArtifactMaterializer.Overlaps(old.Directory, entry.Directory)))
                throw new PublisherOperatorException($"Missing ledger entry for {entry.Site} conflicts with another recorded or verified resource. No records were changed.", "LED02");
        if (missing.Length == 0) return 0;
        Append(root, composition, tag, commit, missing, reconciled: true);
        return missing.Length;
    }

    private static void Validate(VerifiedInstallationEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Site) || entry.Site.Length > 64 ||
            entry.Site.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ||
            string.IsNullOrWhiteSpace(entry.Repository) ||
            string.IsNullOrWhiteSpace(entry.Version) ||
            entry.Commit.Length != 40 || !entry.Commit.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(entry.Directory) ||
            string.IsNullOrWhiteSpace(entry.Pool) ||
            entry.Port is < 1024 or > 65535 || entry.Scheme is not ("http" or "https"))
            throw new InvalidDataException("Invalid verified installation participant.");
    }
}
