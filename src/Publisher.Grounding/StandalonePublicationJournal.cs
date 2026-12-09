using System.Text.Json;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Target-root-owned append-only-in-meaning attempt snapshots. Every phase is
// durably flushed and replaced before the corresponding external effect.
// Admission depends on recorded effect scope and current target observation.
// Unknown effects remain unresolved; no destructive recovery is authorized.
internal sealed class StandalonePublicationJournal : IDisposable
{
    private readonly FileStream gate;
    private readonly string path;
    private readonly StandaloneInstallationPlan plan;
    private readonly List<(DateTimeOffset At, string Phase, string? Target)> events = new();

    public Guid Id { get; }

    // A fixed, non-secret phase label for safe failure reporting.
    public string LastPhase => events.Count == 0 ? "not opened" : events[^1].Phase;
    public bool ProvisioningRequested => events.Any(e => e.Phase == "ProvisioningStarted");
    public string? LastTarget => events.Count == 0 ? null : events[^1].Target;
    public string JournalPath => path;

    private StandalonePublicationJournal(Guid id, FileStream gate, string path, StandaloneInstallationPlan plan)
    {
        this.gate = gate;
        this.path = path;
        this.plan = plan;
        Id = id;
    }

    internal static (FileStream Gate, string Directory) AcquireGate(string root, bool create)
    {
        VerifiedArtifactMaterializer.RequireUnlinkedDirectory(root);
        var publisher = Path.Combine(root, ".publisher");
        var journal = Path.Combine(publisher, "attempts");
        PrivateJournalDirectory.Ensure(publisher, create);
        PrivateJournalDirectory.Ensure(journal, create);
        if (!Directory.Exists(journal))
            throw new IOException("Standalone attempt directory is missing.");
        var gatePath = Path.Combine(journal, ".apply.lock");
        if (File.Exists(gatePath) && (File.GetAttributes(gatePath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked publication admission lock is forbidden.");
        try
        {
            return (new FileStream(gatePath, create ? FileMode.OpenOrCreate : FileMode.Open, FileAccess.ReadWrite, FileShare.None), journal);
        }
        catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) is 32 or 33)
        {
            throw new PublisherOperatorException("Another Publisher operation holds the installation-root lock. No concurrent apply or reconciliation is allowed.", "APP03");
        }
    }

    // A successful no-op verifies the target under the same exclusive lock,
    // but must not append a fictitious publication attempt or ledger delta.
    internal static void VerifyUnderLock(StandaloneInstallationPlan plan, Action verify)
    {
        var (gate, journal) = AcquireGate(plan.Root.Value, create: false);
        using (gate)
        {
            RequireAdmission(plan.Root.Value, journal, StandaloneAdmission.Scope(plan));
            verify();
        }
    }

    internal static string[] AttemptFiles(string journal)
    {
        var files = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Directory.EnumerateFileSystemEntries(journal))
        {
            var name = Path.GetFileName(entry);
            if (name.Equals(".apply.lock", StringComparison.OrdinalIgnoreCase)) continue;
            if (!name.StartsWith("attempt-", StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.Ordinal) ||
                name.Length != "attempt-".Length + 32 + ".json".Length ||
                !name.AsSpan("attempt-".Length, 32).ToString().All(Uri.IsHexDigit) ||
                !names.Add(name) || !File.Exists(entry) ||
                (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0 ||
                new FileInfo(entry).Length > 1_048_576)
                throw new IOException("Unexpected or incomplete standalone journal entry blocks admission.");
            files.Add(entry);
        }
        return files.ToArray();
    }

    internal static JsonDocument ReadRecord(string file) =>
        JsonDocument.Parse(File.ReadAllBytes(file), new JsonDocumentOptions { MaxDepth = 24 });

    internal static void RequireAdmission(string root, string journal, IReadOnlyList<StandaloneResourceScope> requested)
    {
        foreach (var existing in AttemptFiles(journal))
        {
            try
            {
                using var record = ReadRecord(existing);
                var state = record.RootElement;
                _ = StandaloneAdmission.RequireEnvelope(state, existing, root);
                var events = state.GetProperty("events");
                if (events.ValueKind != JsonValueKind.Array || events.GetArrayLength() == 0)
                    throw new InvalidDataException("Empty attempt history.");
                if (events[events.GetArrayLength() - 1].GetProperty("phase").GetString() == "Succeeded" ||
                    StandaloneAttemptRecovery.HasValidClosure(state) ||
                    StandaloneAdmission.IsRecognizedPreparationOnly(state, existing, root) ||
                    StandaloneAdmission.IsDisjointBeforeHandoff(state, existing, root, requested))
                    continue;
            }
            catch (Exception e) when (StandaloneAdmission.InvalidEvidence(e))
            { /* Unknown scope is not evidence of independence. */ }
            throw new PublisherOperatorException($"Attempt {Path.GetFileName(existing)} blocks admission: unresolved or unrecognized effects may overlap requested sites, pools, paths or ports, or may have reached configuration/startup. Inspect its history; do not delete it.", "APP04");
        }
    }

    public static StandalonePublicationJournal Open(StandaloneInstallationPlan plan)
    {
        var (gate, journal) = AcquireGate(plan.Root.Value, create: true);
        FileStream? lockStream = gate;
        try
        {
            RequireAdmission(plan.Root.Value, journal, StandaloneAdmission.Scope(plan));
            var id = Guid.NewGuid();
            var result = new StandalonePublicationJournal(id, lockStream, Path.Combine(journal,
                "attempt-" + id.ToString("N") + ".json"), plan);
            result.Record("Opened");
            lockStream = null;
            return result;
        }
        finally { lockStream?.Dispose(); }
    }

    // The same root lock guards attempts, recovery and verified state writes.
    // No provisioning, cleanup, configuration read or state transition is performed.
    internal static Guid ReconcileBeforeProvisioning(StandaloneDifferentialCandidate accepted, Guid attemptId,
        Func<StandaloneInstallationPlan, Publisher.Spaces.Evidence.StandaloneIisObservation> observe,
        Action<StandaloneInstallationPlan.Target> verifyHealth)
    {
        if (attemptId == Guid.Empty || accepted.HasBlocks || !accepted.RequiresChanges)
            throw new IOException("Reconciliation requires an explicit attempt and an unblocked candidate with new targets.");
        var plan = accepted.Plan;
        var (gate, journal) = AcquireGate(plan.Root.Value, create: false);
        using (gate)
        {
            var path = AttemptFiles(journal).SingleOrDefault(file =>
                Path.GetFileName(file).Equals("attempt-" + attemptId.ToString("N") + ".json",
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new PublisherOperatorException("The specified standalone attempt is missing.", "REC02");
            using var record = ReadRecord(path);
            var state = record.RootElement;
            var (started, provisioningRequested) = StandaloneAttemptRecovery.RequireMatchingAttempt(state, plan, attemptId);
            var selected = accepted.Selected.Select(t => t.SiteName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (provisioningRequested ? !started.SetEquals(selected) : !started.IsSubsetOf(selected))
                throw new PublisherOperatorException("Previously prepared targets must be absent and, after provisioning, the absent set must exactly match them.", "REC08");
            if (provisioningRequested)
            {
                var ledger = FileVerifiedInstallationLedger.Read(plan.Root.Value);
                if (selected.Any(ledger.Participants.ContainsKey))
                    throw new PublisherOperatorException("An absent target is still recorded in the verified ledger. Resolve the contradiction before closing the attempt.", "LED02");
            }

            Publisher.Spaces.Evidence.StandaloneIisObservation Reobserve()
            {
                var current = observe(plan);
                if (!current.IsElevated || !current.IisAvailable)
                    throw new IOException("Reconciliation requires elevated, local IIS observation.");
                var checkedCandidate = StandaloneDifferentialCandidate.Transform(new(plan, current)).Match(
                    Succ: value => value, Fail: _ => throw new IOException("Reconciliation requires complete IIS observation."));
                if (checkedCandidate.HasBlocks || !checkedCandidate.Decisions.Select(x => (x.Target.SiteName, x.Operation.Value))
                    .SequenceEqual(accepted.Decisions.Select(x => (x.Target.SiteName, x.Operation.Value))))
                    throw new IOException("Installation state changed or is not safely attributable.");
                foreach (var target in accepted.Selected)
                {
                    // Directory.Exists alone can hide an occupied regular file
                    // or an inaccessible destination. Require actual absence.
                    try
                    {
                        _ = File.GetAttributes(target.Destination.Value);
                        throw new IOException("A new target path is already occupied.");
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                }
                return current;
            }
            var before = Reobserve();
            foreach (var target in accepted.Conserved) verifyHealth(target);
            var after = Reobserve();
            foreach (var target in accepted.Conserved)
            {
                var previous = before.Targets.Single(t => t.SiteName == target.SiteName);
                var current = after.Targets.Single(t => t.SiteName == target.SiteName);
                if (previous.InstalledVersion != current.InstalledVersion)
                    throw new IOException("Conserved installation provenance changed during reconciliation.");
            }
            var temp = Path.Combine(journal, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                        StandaloneAttemptRecovery.WriteClosure(writer, state, accepted, after, provisioningRequested);
                    stream.Flush(flushToDisk: true);
                }
                if (new FileInfo(temp).Length > 1_048_576)
                    throw new IOException("Reconciled attempt exceeds the bounded journal format.");
                using (var closed = ReadRecord(temp))
                    if (!StandaloneAttemptRecovery.HasValidClosure(closed.RootElement))
                        throw new IOException("Reconciled attempt did not produce valid closure evidence.");
                File.Move(temp, path, overwrite: true);
                return attemptId;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public void Record(string phase, string? target = null)
    {
        if (string.IsNullOrWhiteSpace(phase) || (target is not null &&
            !plan.Targets.Any(t => t.SiteName == target)))
            throw new ArgumentException("Invalid publication phase or target.");
        var next = (At: DateTimeOffset.UtcNow, Phase: phase, Target: target);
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
                        writer.WriteString("pool", targetEntry.Pool.Value);
                        writer.WriteNumber("port", new Uri(targetEntry.Address.Value).Port);
                        writer.WriteString("scheme", new Uri(targetEntry.Address.Value).Scheme);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteStartArray("events");
                    foreach (var e in events.Append(next))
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
            events.Add(next);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // A durable, strictly allowlisted diagnostic for failed preparation.
    // Does not persist raw build output, arguments, environment or secrets.
    public string RecordDiagnostic(PreparationCommandDiagnostic diagnostic) =>
        WriteDiagnostic(plan.Root.Value, Id, LastPhase, diagnostic);

    internal static string WriteDiagnostic(string deploymentRoot, Guid attempt, string phase, PreparationCommandDiagnostic diagnostic)
    {
        var root = Path.Combine(deploymentRoot, ".publisher", "diagnostics");
        PrivateJournalDirectory.Ensure(root, create: true);
        var file = Path.Combine(root, "diagnostic-" + attempt.ToString("N") + ".json");
        var temp = Path.Combine(root, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    json.WriteStartObject();
                    json.WriteNumber("schemaVersion", 1);
                    json.WriteString("attempt", attempt.ToString("N"));
                    json.WriteString("phase", phase);
                    json.WriteString("participant", diagnostic.Participant);
                    json.WriteString("project", diagnostic.Project);
                    json.WriteString("command", diagnostic.Phase);
                    if (diagnostic.ExitCode.HasValue) json.WriteNumber("exitCode", diagnostic.ExitCode.Value);
                    else json.WriteNull("exitCode");
                    json.WriteNumber("durationMilliseconds", diagnostic.DurationMilliseconds);
                    json.WriteString("failure", diagnostic.Failure);
                    json.WriteStartArray("codes");
                    foreach (var code in diagnostic.Codes) json.WriteStringValue(code);
                    json.WriteEndArray();
                    json.WriteStartArray("details");
                    foreach (var detail in diagnostic.Details ?? [])
                    {
                        json.WriteStartObject();
                        json.WriteString("code", detail.Code);
                        if (detail.File is not null) json.WriteString("file", detail.File);
                        if (detail.Line.HasValue) json.WriteNumber("line", detail.Line.Value);
                        if (detail.Column.HasValue) json.WriteNumber("column", detail.Column.Value);
                        json.WriteString("description", detail.Description);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    if (diagnostic.PhysicalWorkspace is not null)
                        json.WriteString("physicalWorkspace", diagnostic.PhysicalWorkspace);
                    json.WriteEndObject();
                    json.Flush();
                }
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, file);
            return file;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Dispose() => gate.Dispose();
}
