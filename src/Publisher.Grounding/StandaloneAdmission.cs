using System.Text.Json;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Scope of Publisher-controlled IIS and disk effects. Unknown scope is not
// evidence of independence, and startup may have effects beyond this scope.
internal sealed record StandaloneResourceScope(string Site, string Pool, string Directory, int Port);

internal static class StandaloneAdmission
{
    internal static StandaloneResourceScope[] Scope(StandaloneInstallationPlan plan) =>
        plan.Targets.Select(t => new StandaloneResourceScope(t.SiteName, t.Pool.Value,
            t.Destination.Value, new Uri(t.Address.Value).Port)).ToArray();

    internal static StandaloneResourceScope[] Scope(SingleServiceInitPlan plan) =>
        [new(plan.Name, plan.Name, plan.Destination, plan.Port)];

    internal static bool IsRecognizedPreparationOnly(JsonElement state, string file, string root)
    {
        try
        {
            var names = RequireEnvelope(state, file, root);
            var history = state.GetProperty("events").EnumerateArray().ToArray();
            RequirePreparation(state, history, names);
            return true;
        }
        catch (Exception e) when (InvalidEvidence(e)) { return false; }
    }

    // All recorded targets are treated as potentially affected (including
    // conserved targets); this is intentionally conservative for older plans.
    // Admit disjoint effects only before owner handoff/start, when the prior
    // scope is complete and the new candidate is independently reobserved.
    internal static bool IsDisjointBeforeHandoff(JsonElement state, string file, string root,
        IReadOnlyList<StandaloneResourceScope> requested)
    {
        try
        {
            var names = RequireEnvelope(state, file, root);
            var previous = state.GetProperty("targets").EnumerateArray().Select(t =>
                new StandaloneResourceScope(t.GetProperty("site").GetString()!,
                    t.GetProperty("pool").GetString()!, t.GetProperty("directory").GetString()!,
                    t.GetProperty("port").GetInt32())).ToArray();
            if (previous.Any(t => !string.Equals(t.Pool, t.Site, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(t.Directory, root + "\\" + t.Site, StringComparison.OrdinalIgnoreCase) ||
                t.Port is < 1024 or > 65535) ||
                previous.Select(t => t.Port).Distinct().Count() != previous.Length)
                return false;

            var events = state.GetProperty("events").EnumerateArray().ToArray();
            var provision = Array.FindIndex(events, e => e.GetProperty("phase").GetString() == "ProvisioningStarted");
            if (provision <= 0 || events[provision - 1].GetProperty("phase").GetString() != "Prepared")
                return false;
            RequirePreparation(state, events[..provision], names);

            bool single = state.TryGetProperty("publicationKind", out _);
            string? active = null;
            string last = "Prepared";
            var copies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = provision; i < events.Length; i++)
            {
                var e = events[i];
                if (!e.GetProperty("at").TryGetDateTimeOffset(out _)) return false;
                var phase = e.GetProperty("phase").GetString();
                var target = e.TryGetProperty("target", out var raw) ? raw.GetString() : null;
                var global = single ? target is not null && names.Contains(target) : target is null;
                var allowed = phase switch
                {
                    "ProvisioningStarted" => last == "Prepared" && global,
                    "Provisioned" => last == "ProvisioningStarted" && global,
                    "CopyStarted" => (last is "Provisioned" or "CopyVerified") &&
                        target is not null && names.Contains(target) && copies.Add(target),
                    "CopyVerified" => last == "CopyStarted" && target is not null &&
                        string.Equals(target, active, StringComparison.OrdinalIgnoreCase),
                    "InterventionRequired" => i == events.Length - 1 && global,
                    _ => false
                };
                if (!allowed) return false;
                if (phase == "CopyStarted") active = target;
                last = phase!;
            }
            return previous.All(old => requested.All(next =>
                !string.Equals(old.Site, next.Site, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(old.Pool, next.Pool, StringComparison.OrdinalIgnoreCase) &&
                !Overlaps(old.Directory, next.Directory) && old.Port != next.Port));
        }
        catch (Exception e) when (InvalidEvidence(e)) { return false; }
    }

    internal static HashSet<string> RequireEnvelope(JsonElement state, string file, string root)
    {
        if (state.GetProperty("schemaVersion").GetInt32() != 1 ||
            !Guid.TryParseExact(state.GetProperty("attempt").GetString(), "N", out var id) ||
            id == Guid.Empty ||
            !string.Equals(Path.GetFileName(file), "attempt-" + id.ToString("N") + ".json", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(state.GetProperty("root").GetString(), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Attempt envelope does not identify this root and file.");
        var targets = state.GetProperty("targets").EnumerateArray().ToArray();
        var names = targets.Select(t => t.GetProperty("site").GetString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0 || names.Count != targets.Length || names.Count > 256 ||
            names.Any(n => n.Length is < 1 or > 64 || !n.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new InvalidDataException("Attempt target identities are invalid.");
        if (state.TryGetProperty("publicationKind", out var kind) &&
            (kind.GetString() != "StandaloneServiceInit" || names.Count != 1))
            throw new InvalidDataException("Unknown standalone attempt kind.");
        return names;
    }

    private static void RequirePreparation(JsonElement state, JsonElement[] history, HashSet<string> names)
    {
        if (history.Length == 0) throw new InvalidDataException("Attempt history is empty.");
        if (!state.TryGetProperty("publicationKind", out _))
        {
            StandaloneAttemptRecovery.RequirePreProvisioning(history, names);
            return;
        }

        var expected = new[] { "Opened", "PreparationStarted", "PinnedSourceAcquired",
            "ArtifactRestoreStarted", "ArtifactPublishStarted", "Prepared" };
        for (int i = 0; i < history.Length; i++)
        {
            var entry = history[i];
            if (!entry.GetProperty("at").TryGetDateTimeOffset(out _) ||
                !names.Contains(entry.GetProperty("target").GetString() ?? ""))
                throw new InvalidDataException("Invalid init event evidence.");
            var phase = entry.GetProperty("phase").GetString();
            if (phase == "InterventionRequired" && i > 0 && i == history.Length - 1) return;
            if (i >= expected.Length || phase != expected[i])
                throw new InvalidDataException("Init history is not recognized preparation.");
        }
    }

    private static bool Overlaps(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
        a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) ||
        b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);

    internal static bool InvalidEvidence(Exception e) =>
        e is IOException or InvalidDataException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException or JsonException;
}
