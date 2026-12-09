using System.Text.Json;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Shares the Standalone root admission lock and schema-1 attempt envelope.
// A failed init blocks subsequent operations until an operator reconciles it.
internal sealed class SingleServiceAttemptJournal : IDisposable
{
    private readonly FileStream gate;
    private readonly string filename;
    private readonly SingleServiceInitPlan plan;
    private readonly List<(DateTimeOffset At, string Phase)> events = new();
    public Guid Id { get; }
    public string LastPhase => events.Count == 0 ? "not opened" : events[^1].Phase;
    public bool ProvisioningRequested => events.Any(e => e.Phase == "ProvisioningStarted");
    public string JournalPath => filename;
    public string RecordDiagnostic(PreparationCommandDiagnostic diagnostic) =>
        StandalonePublicationJournal.WriteDiagnostic(plan.Root.Value, Id, LastPhase, diagnostic);

    private SingleServiceAttemptJournal(FileStream gate, string filename,
        SingleServiceInitPlan plan, Guid id)
    {
        this.gate = gate;
        this.filename = filename;
        this.plan = plan;
        Id = id;
    }

    public static SingleServiceAttemptJournal Open(SingleServiceInitPlan plan)
    {
        var (gate, directory) = StandalonePublicationJournal.AcquireGate(plan.Root.Value, create: true);
        try
        {
            StandalonePublicationJournal.RequireAdmission(plan.Root.Value, directory, StandaloneAdmission.Scope(plan));
            var id = Guid.NewGuid();
            var journal = new SingleServiceAttemptJournal(gate,
                Path.Combine(directory, "attempt-" + id.ToString("N") + ".json"), plan, id);
            journal.Record("Opened");
            return journal;
        }
        catch { gate.Dispose(); throw; }
    }

    public void Record(string phase)
    {
        if (string.IsNullOrWhiteSpace(phase))
            throw new ArgumentException("Invalid publication phase.", nameof(phase));
        var next = (At: DateTimeOffset.UtcNow, Phase: phase);
        var temp = Path.Combine(Path.GetDirectoryName(filename)!,
            "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("schemaVersion", 1);
                    writer.WriteString("attempt", Id.ToString("N"));
                    writer.WriteString("composition", plan.Version.Repository.Value);
                    writer.WriteString("tag", plan.Version.Tag.Value);
                    writer.WriteString("commit", plan.Version.TargetObject.Value);
                    writer.WriteString("environment", "Staging");
                    writer.WriteString("root", plan.Root.Value);
                    writer.WriteString("publicationKind", "StandaloneServiceInit");
                    writer.WriteStartArray("targets");
                    writer.WriteStartObject();
                    writer.WriteString("site", plan.Name);
                    writer.WriteString("repository", plan.Version.Repository.Value);
                    writer.WriteString("version", plan.Version.Tag.Value);
                    writer.WriteString("commit", plan.Version.TargetObject.Value);
                    writer.WriteString("directory", plan.Destination);
                    writer.WriteString("pool", plan.Name);
                    writer.WriteNumber("port", plan.Port);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    writer.WriteStartArray("events");
                    foreach (var item in events.Append(next))
                    {
                        writer.WriteStartObject();
                        writer.WriteString("at", item.At);
                        writer.WriteString("phase", item.Phase);
                        writer.WriteString("target", plan.Name);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                    writer.Flush();
                }
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, filename, overwrite: true);
            events.Add(next);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Dispose() => gate.Dispose();
}
