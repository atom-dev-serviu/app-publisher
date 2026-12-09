using System.Text.Json;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Evidence for a narrow terminal outcome, NOT an installed provenance record.
// A missing provisioning event alone is insufficient: the caller also observes
// every target while holding the root lock and verifies conserved HTTP health.
internal static class StandaloneAttemptRecovery
{
    internal const string Closed = "ClosedWithoutInstallation";
    private const string Scope = "PublisherProvisioningNotStarted";
    private const string PartialScope = "PublisherPreHandoffHttpResourcesAbsent";

    internal static (HashSet<string> Prepared, bool ProvisioningRequested) RequireMatchingAttempt(JsonElement record, StandaloneInstallationPlan plan, Guid id)
    {
        if (record.TryGetProperty("publicationKind", out _) ||
            record.GetProperty("schemaVersion").GetInt32() != 1 ||
            !string.Equals(record.GetProperty("attempt").GetString(), id.ToString("N"), StringComparison.OrdinalIgnoreCase) ||
            record.GetProperty("composition").GetString() != plan.Composition.Version.Repository.Value ||
            record.GetProperty("tag").GetString() != plan.Composition.Version.Tag.Value ||
            record.GetProperty("commit").GetString() != plan.Composition.Version.TargetObject.Value ||
            record.GetProperty("environment").GetString() != plan.Environment.Value ||
            !string.Equals(record.GetProperty("root").GetString(), plan.Root.Value, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The attempt does not identify the same pinned Composition, environment and deployment root.");

        var targets = record.GetProperty("targets").EnumerateArray().ToArray();
        if (targets.Length != plan.Targets.Count())
            throw new IOException("Attempt target coverage differs from the pinned plan.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in targets)
        {
            var site = raw.GetProperty("site").GetString() ?? "";
            var target = plan.Targets.SingleOrDefault(t => t.SiteName.Equals(site, StringComparison.OrdinalIgnoreCase));
            if (target is null || !names.Add(site) ||
                raw.GetProperty("repository").GetString() != target.Owner.Source.Repository.Value ||
                raw.GetProperty("version").GetString() != target.Owner.Tag.Value ||
                raw.GetProperty("commit").GetString() != target.Owner.Source.Commit.Value ||
                !string.Equals(raw.GetProperty("directory").GetString(), target.Destination.Value, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Attempt target provenance differs from the pinned plan.");
        }
        var history = record.GetProperty("events").EnumerateArray().ToArray();
        if (!history.Any(e => e.GetProperty("phase").GetString() == "ProvisioningStarted"))
            return (RequirePreProvisioning(history, names), false);

        var prepared = RequirePreHandoff(history, names);
        // Older attempts did not record enough endpoint evidence to certify
        // removal of the precise resources. HTTPS additionally has HTTP.sys
        // certificate bindings that the current observer does not establish.
        RequirePartialResourceScope(record, names, prepared);
        foreach (var raw in targets)
        {
            var site = raw.GetProperty("site").GetString()!;
            var target = plan.Targets.Single(t => t.SiteName.Equals(site, StringComparison.OrdinalIgnoreCase));
            var address = new Uri(target.Address.Value);
            if (raw.GetProperty("port").GetInt32() != address.Port ||
                raw.GetProperty("scheme").GetString() != address.Scheme ||
                !string.Equals(raw.GetProperty("pool").GetString(), target.Pool.Value, StringComparison.OrdinalIgnoreCase))
                throw new PublisherOperatorException("Recorded site, pool, port or scheme differs from the current pinned plan. Reconciliation cannot infer resource identity.", "REC05");
        }
        return (prepared, true);
    }

    internal static HashSet<string> RequirePreProvisioning(JsonElement[] events, HashSet<string> targets)
    {
        if (events.Length == 0) throw new IOException("Attempt history is empty.");
        var started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string previous = "";
        string? activeTarget = null;
        for (int i = 0; i < events.Length; i++)
        {
            var e = events[i];
            if (!e.GetProperty("at").TryGetDateTimeOffset(out _))
                throw new IOException("Attempt event timestamp is invalid.");
            var phase = e.GetProperty("phase").GetString();
            var target = e.TryGetProperty("target", out var t) ? t.GetString() : null;
            bool allowed = phase switch
            {
                "Opened" => i == 0 && target is null,
                "ExistingBaselineVerified" => previous == "Opened" && target is null,
                "PreparationStarted" => (previous is "Opened" or "ExistingBaselineVerified") && target is null,
                "PinnedSourceAcquired" => previous == "PreparationStarted" && target is null,
                "ArtifactRestoreStarted" => (previous is "PinnedSourceAcquired" or "ArtifactPrepared") &&
                    target is not null && targets.Contains(target) && started.Add(target),
                "ArtifactBuildStarted" => previous == "ArtifactRestoreStarted" && target is not null &&
                    string.Equals(target, activeTarget, StringComparison.OrdinalIgnoreCase),
                "ArtifactPublishStarted" => previous == "ArtifactBuildStarted" && target is not null &&
                    string.Equals(target, activeTarget, StringComparison.OrdinalIgnoreCase),
                "ArtifactPrepared" => previous == "ArtifactPublishStarted" && target is not null &&
                    string.Equals(target, activeTarget, StringComparison.OrdinalIgnoreCase),
                "Prepared" => previous == "ArtifactPrepared" && target is null,
                "InterventionRequired" => i > 0 && i == events.Length - 1 && target is null,
                _ => false
            };
            if (!allowed)
                throw new IOException("Attempt may have reached external provisioning or has an unrecognized phase history; manual intervention required.");
            if (phase == "ArtifactRestoreStarted") activeTarget = target;
            previous = phase!;
        }
        return started;
    }

    // This is deliberately not a general recovery state machine. A known
    // prefix ending before configuration handoff is sufficient only when all
    // previously prepared targets are independently proven absent.
    internal static HashSet<string> RequirePreHandoff(JsonElement[] history, HashSet<string> names)
    {
        var provision = Array.FindIndex(history, e => e.GetProperty("phase").GetString() == "ProvisioningStarted");
        if (provision <= 0 || history[provision - 1].GetProperty("phase").GetString() != "Prepared")
            throw new PublisherOperatorException("Recognized completed preparation is required before partial-effect reconciliation.", "REC10");
        var prepared = RequirePreProvisioning(history[..provision], names);
        if (prepared.Count == 0)
            throw new PublisherOperatorException("No prepared target identities were recorded.", "REC11");
        var copied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string last = "Prepared";
        string? active = null;
        for (int i = provision; i < history.Length; i++)
        {
            var e = history[i];
            var phase = e.GetProperty("phase").GetString();
            var target = e.TryGetProperty("target", out var t) ? t.GetString() : null;
            bool valid = e.GetProperty("at").TryGetDateTimeOffset(out _) && (phase switch
            {
                "ProvisioningStarted" => last == "Prepared" && target is null,
                "Provisioned" => last == "ProvisioningStarted" && target is null,
                "CopyStarted" => (last is "Provisioned" or "CopyVerified") && target is not null &&
                    prepared.Contains(target) && copied.Add(target),
                "CopyVerified" => last == "CopyStarted" && target is not null &&
                    string.Equals(target, active, StringComparison.OrdinalIgnoreCase),
                "InterventionRequired" => i == history.Length - 1 && target is null,
                _ => false
            });
            if (!valid)
                throw new PublisherOperatorException("Attempt reached configuration handoff/startup or contains unrecognized effects. No closure is authorized; the owner must investigate external effects separately.", "REC10");
            if (phase == "CopyStarted") active = target;
            last = phase!;
        }
        return prepared;
    }

    private static void RequirePartialResourceScope(JsonElement record, HashSet<string> names, HashSet<string> prepared)
    {
        var root = record.GetProperty("root").GetString()!;
        var ports = new HashSet<int>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in record.GetProperty("targets").EnumerateArray())
        {
            var site = target.GetProperty("site").GetString() ?? "";
            if (!names.Contains(site) || !seen.Add(site) ||
                !target.TryGetProperty("pool", out var pool) ||
                !string.Equals(pool.GetString(), site, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(target.GetProperty("directory").GetString(), root + "\\" + site, StringComparison.OrdinalIgnoreCase) ||
                !target.TryGetProperty("port", out var port) || !port.TryGetInt32(out var n) ||
                n is < 1024 or > 65535 || !ports.Add(n) ||
                !target.TryGetProperty("scheme", out var scheme) ||
                scheme.GetString() is not ("http" or "https") ||
                (prepared.Contains(site) && scheme.GetString() != "http"))
                throw new PublisherOperatorException("Partial reconciliation needs complete recorded site, pool, path, port and scheme evidence. HTTPS provisioning residue is not supported.", "REC11");
        }
        if (!seen.SetEquals(names))
            throw new PublisherOperatorException("Incomplete recorded target scope.", "REC11");
    }

    internal static bool HasValidClosure(JsonElement record)
    {
        try
        {
            var targets = record.GetProperty("targets").EnumerateArray()
                .Select(x => x.GetProperty("site").GetString() ?? "").ToArray();
            var names = targets.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Count == 0 || names.Count != targets.Length || names.Contains("")) return false;
            var events = record.GetProperty("events").EnumerateArray().ToArray();
            if (events.Length < 2) return false;
            var closure = events[^1];
            if (closure.GetProperty("phase").GetString() != Closed ||
                !closure.GetProperty("at").TryGetDateTimeOffset(out _) ||
                closure.TryGetProperty("target", out _)) return false;
            var proof = closure.GetProperty("verification");
            var scope = proof.GetProperty("scope").GetString();
            if (scope is not (Scope or PartialScope) ||
                proof.GetProperty("lastRecordedPhase").GetString() != events[^2].GetProperty("phase").GetString())
                return false;
            var partial = scope == PartialScope;
            var started = partial ? RequirePreHandoff(events[..^1], names) : RequirePreProvisioning(events[..^1], names);
            if (partial) RequirePartialResourceScope(record, names, started);
            var observed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var evidence in proof.GetProperty("targets").EnumerateArray())
            {
                var site = evidence.GetProperty("site").GetString() ?? "";
                if (!names.Contains(site) || !observed.Add(site)) return false;
                switch (evidence.GetProperty("outcome").GetString())
                {
                    case "Absent": empty.Add(site); break;
                    case "ConservedHttp200":
                        if (!Guid.TryParseExact(evidence.GetProperty("originAttemptId").GetString(), "N", out var origin) ||
                            origin == Guid.Empty ||
                            string.Equals(record.GetProperty("attempt").GetString(), origin.ToString("N"), StringComparison.OrdinalIgnoreCase))
                            return false;
                        break;
                    default: return false;
                }
            }
            return empty.Count > 0 && observed.SetEquals(names) &&
                (partial ? started.SetEquals(empty) : started.IsSubsetOf(empty));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or KeyNotFoundException or FormatException)
        { return false; }
    }

    internal static void WriteClosure(Utf8JsonWriter writer, JsonElement record,
        StandaloneDifferentialCandidate candidate, StandaloneIisObservation observation, bool provisioningRequested = false)
    {
        writer.WriteStartObject();
        foreach (var property in record.EnumerateObject())
        {
            if (property.NameEquals("events")) continue;
            property.WriteTo(writer);
        }
        writer.WriteStartArray("events");
        var history = record.GetProperty("events").EnumerateArray().ToArray();
        foreach (var e in history) e.WriteTo(writer);
        writer.WriteStartObject();
        writer.WriteString("at", DateTimeOffset.UtcNow);
        writer.WriteString("phase", Closed);
        writer.WriteStartObject("verification");
        writer.WriteString("scope", provisioningRequested ? PartialScope : Scope);
        writer.WriteString("lastRecordedPhase", history[^1].GetProperty("phase").GetString());
        writer.WriteStartArray("targets");
        foreach (var decision in candidate.Decisions)
        {
            writer.WriteStartObject();
            writer.WriteString("site", decision.Target.SiteName);
            if (decision.Operation == DifferentialOperationKind.Install)
                writer.WriteString("outcome", "Absent");
            else
            {
                var manifest = observation.Targets.Single(t => t.SiteName == decision.Target.SiteName).InstalledVersion!;
                writer.WriteString("outcome", "ConservedHttp200");
                writer.WriteString("originAttemptId", manifest.AttemptId);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
    }
}
