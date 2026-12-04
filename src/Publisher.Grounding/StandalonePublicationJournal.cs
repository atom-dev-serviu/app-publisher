using System.Text.Json;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Target-root-owned append-only-in-meaning attempt snapshots. Every phase is
// durably flushed and replaced before the corresponding external effect.
// A prior non-successful attempt blocks new admission until manually resolved;
// this implementation deliberately has no destructive recovery command.
internal sealed class StandalonePublicationJournal : IDisposable
{
    private readonly FileStream gate;
    private readonly string path;
    private readonly StandaloneInstallationPlan plan;
    private readonly List<(DateTimeOffset At, string Phase, string? Target)> events = new();

    public Guid Id { get; }

    // A fixed, non-secret phase label for safe failure reporting.
    public string LastPhase => events.Count == 0 ? "not opened" : events[^1].Phase;

    private StandalonePublicationJournal(Guid id, FileStream gate, string path, StandaloneInstallationPlan plan)
    {
        this.gate = gate;
        this.path = path;
        this.plan = plan;
        Id = id;
    }

    public static StandalonePublicationJournal Open(StandaloneInstallationPlan plan)
    {
        var root = plan.Root.Value;
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(root);
        var publisher = Path.Combine(root, ".publisher");
        var journal = Path.Combine(publisher, "attempts");
        PrivateJournalDirectory.Ensure(publisher, create: true);
        PrivateJournalDirectory.Ensure(journal, create: true);
        var gatePath = Path.Combine(journal, ".apply.lock");
        if (File.Exists(gatePath) && (File.GetAttributes(gatePath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked publication admission lock is forbidden.");
        FileStream? lockStream = null;
        try
        {
            lockStream = new FileStream(gatePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            foreach (var existing in Directory.EnumerateFiles(journal, "attempt-*.json"))
            {
                if ((File.GetAttributes(existing) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked attempt record is forbidden.");
                using var record = JsonDocument.Parse(File.ReadAllBytes(existing), new JsonDocumentOptions
                {
                    MaxDepth = 24
                });
                var state = record.RootElement;
                if (!state.TryGetProperty("schemaVersion", out var schema) || schema.GetInt32() != 1 ||
                    !state.TryGetProperty("events", out var rawEvents) ||
                    rawEvents.ValueKind != JsonValueKind.Array ||
                    rawEvents.GetArrayLength() == 0 ||
                    rawEvents[rawEvents.GetArrayLength() - 1].GetProperty("phase").GetString() != "Succeeded")
                    throw new IOException("An unresolved or unrecognized standalone publication attempt blocks new installation.");
            }
            var id = Guid.NewGuid();
            var result = new StandalonePublicationJournal(id, lockStream, Path.Combine(journal,
                "attempt-" + id.ToString("N") + ".json"), plan);
            result.Record("Opened");
            lockStream = null;
            return result;
        }
        finally { lockStream?.Dispose(); }
    }

    public void Record(string phase, string? target = null)
    {
        if (string.IsNullOrWhiteSpace(phase) || (target is not null &&
            !plan.Targets.Any(t => t.SiteName == target)))
            throw new ArgumentException("Invalid publication phase or target.");
        events.Add((DateTimeOffset.UtcNow, phase, target));
        var temp = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", 1);
                    writer.WriteString("attempt", Id.ToString("N"));
                    writer.WriteString("composition", plan.Composition.Version.Repository.Value);
                    writer.WriteString("tag", plan.Composition.Version.Tag.Value);
                    writer.WriteString("commit", plan.Composition.Version.TargetObject.Value);
                    writer.WriteString("environment", plan.Environment.Value);
                    writer.WriteString("root", plan.Root.Value);
                    writer.WriteStartArray("targets");
                    foreach (var targetEntry in plan.Targets)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("site", targetEntry.SiteName);
                        writer.WriteString("repository", targetEntry.Owner.Source.Repository.Value);
                        writer.WriteString("version", targetEntry.Owner.Tag.Value);
                        writer.WriteString("commit", targetEntry.Owner.Source.Commit.Value);
                        writer.WriteString("directory", targetEntry.Destination.Value);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteStartArray("events");
                    foreach (var e in events)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("at", e.At);
                        writer.WriteString("phase", e.Phase);
                        if (e.Target is not null) writer.WriteString("target", e.Target);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                    writer.Flush();
                }
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Dispose() => gate.Dispose();
}
