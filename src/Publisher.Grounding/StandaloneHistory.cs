using System.Text.Json;

namespace Publisher.Grounding;

// Historical queries never infer live health and never read effective
// application configuration or arbitrary diagnostic messages.
public static class StandaloneHistory
{
    public sealed record Event(DateTimeOffset At, string Phase, string? Target);
    public sealed record Attempt(Guid Id, string Kind, string[] Targets, Event[] Events,
        string? DiagnosticFile, bool PreparationOnly, bool Closed);
    public sealed record InstalledSite(string Site, string Commit, int Port, string Scheme);
    public sealed record RecordedState(string? Head, InstalledSite[] Sites);

    private static readonly HashSet<string> Phases = new(StringComparer.Ordinal)
    {
        "Opened", "ExistingBaselineVerified", "PreparationStarted", "PinnedSourceAcquired",
        "ArtifactRestoreStarted", "ArtifactBuildStarted", "ArtifactPublishStarted", "ArtifactPrepared",
        "Prepared", "ProvisioningStarted", "Provisioned", "CopyStarted", "CopyVerified",
        "ConfigurationHandoffStarted", "ConfigurationArtifactVerificationStarted",
        "ConfigurationArtifactVerified", "ConfigurationWebConfigVerificationStarted",
        "ConfigurationWebConfigVerified", "ConfigurationConfirmed", "StartRequested", "HealthVerified",
        "AutoStartFinalizationStarted", "AutoStartFinalized", "AutoStartVerified",
        "ManifestWriting", "ConservedVerified", "WorkspaceCleanupStarted", "WorkspaceCleanupVerified", "WorkspaceCleanupWarning",
        "Succeeded", "InterventionRequired", "ClosedWithoutInstallation"
    };

    public static IReadOnlyList<Attempt> List(string root) => Read<IReadOnlyList<Attempt>>(root, directory =>
        directory is null ? [] : StandalonePublicationJournal.AttemptFiles(directory)
            .Select(file => ReadAttempt(root, file)).OrderBy(x => x.Events[0].At).ToArray());

    public static Attempt Find(string root, Guid id) => Read(root, directory =>
    {
        var file = directory is null ? null : StandalonePublicationJournal.AttemptFiles(directory)
            .SingleOrDefault(p => Path.GetFileName(p).Equals("attempt-" + id.ToString("N") + ".json",
                StringComparison.OrdinalIgnoreCase));
        if (file is null)
            throw new PublisherOperatorException($"Attempt {id:D} was not found under this installation root.", "REC02");
        return ReadAttempt(root, file);
    });

    public static RecordedState State(string root) => Read(root, directory =>
    {
        var ledger = FileVerifiedInstallationLedger.Read(root);
        if (directory is null && ledger.HeadId is not null)
            throw new InvalidDataException("Ledger without attempt directory.");
        return new RecordedState(ledger.HeadId, ledger.Participants.Values
            .OrderBy(e => e.Site, StringComparer.OrdinalIgnoreCase)
            .Select(e => new InstalledSite(e.Site, e.Commit, e.Port, e.Scheme)).ToArray());
    });

    private static T Read<T>(string root, Func<string?, T> action)
    {
        try
        {
            VerifiedArtifactMaterializer.RequireUnlinkedDirectory(root);
            var owner = Path.Combine(root, ".publisher");
            var directory = Path.Combine(owner, "attempts");
            PrivateJournalDirectory.Ensure(owner, create: false);
            PrivateJournalDirectory.Ensure(directory, create: false);
            if (!Directory.Exists(directory)) return action(null);
            // No new lock file is created by a query.
            var (gate, journal) = StandalonePublicationJournal.AcquireGate(root, create: false);
            using (gate) return action(journal);
        }
        catch (PublisherOperatorException) { throw; }
        catch (Exception e) when (StandaloneAdmission.InvalidEvidence(e) || e is UnauthorizedAccessException)
        {
            throw new PublisherOperatorException("Standalone history is inaccessible or invalid; no empty or healthy state was inferred.", "HIS01");
        }
    }

    private static Attempt ReadAttempt(string root, string file)
    {
        using var record = StandalonePublicationJournal.ReadRecord(file);
        var state = record.RootElement;
        var names = StandaloneAdmission.RequireEnvelope(state, file, root);
        var id = Guid.ParseExact(state.GetProperty("attempt").GetString()!, "N");
        var events = state.GetProperty("events").EnumerateArray().Select(e =>
        {
            var phase = e.GetProperty("phase").GetString() ?? "";
            var target = e.TryGetProperty("target", out var t) ? t.GetString() : null;
            if (!Phases.Contains(phase) || (target is not null && !names.Contains(target)) ||
                !e.GetProperty("at").TryGetDateTimeOffset(out var at))
                throw new InvalidDataException("Unrecognized historical event.");
            return new Event(at, phase, target);
        }).ToArray();
        if (events.Length == 0 || events[0].Phase != "Opened")
            throw new InvalidDataException("Attempt has no initial event.");
        var closed = StandaloneAttemptRecovery.HasValidClosure(state);
        if (events[^1].Phase == "ClosedWithoutInstallation" && !closed)
            throw new InvalidDataException("Invalid closure evidence.");
        string? diagnostic = Path.Combine(root, ".publisher", "diagnostics", "diagnostic-" + id.ToString("N") + ".json");
        PrivateJournalDirectory.Ensure(Path.GetDirectoryName(diagnostic)!, create: false);
        if (File.Exists(diagnostic))
        {
            var info = new FileInfo(diagnostic);
            if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 || info.Length > 1_048_576)
                throw new InvalidDataException("Unsafe diagnostic file.");
        }
        else diagnostic = null;
        return new(id, state.TryGetProperty("publicationKind", out _) ? "Init" : "Composition",
            names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(), events, diagnostic,
            StandaloneAdmission.IsRecognizedPreparationOnly(state, file, root), closed);
    }
}
