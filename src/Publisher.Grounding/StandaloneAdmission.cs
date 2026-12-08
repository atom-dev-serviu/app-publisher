using System.Text.Json;

namespace Publisher.Grounding;

// The caller holds the exclusive root lock and revalidates the new candidate
// before provisioning. This only establishes absence of recorded Publisher
// provisioning intent; it does not establish absence of arbitrary build effects.
internal static class StandaloneAdmission
{
    internal static bool IsRecognizedPreparationOnly(JsonElement state, string file, string root)
    {
        try
        {
            if (state.GetProperty("schemaVersion").GetInt32() != 1 ||
                !Guid.TryParseExact(state.GetProperty("attempt").GetString(), "N", out var id) ||
                id == Guid.Empty ||
                !string.Equals(Path.GetFileName(file), "attempt-" + id.ToString("N") + ".json", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(state.GetProperty("root").GetString(), root, StringComparison.OrdinalIgnoreCase))
                return false;
            var targets = state.GetProperty("targets").EnumerateArray().ToArray();
            var names = targets.Select(t => t.GetProperty("site").GetString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Count == 0 || names.Count != targets.Length || names.Contains("")) return false;
            var history = state.GetProperty("events").EnumerateArray().ToArray();
            if (state.TryGetProperty("publicationKind", out var kind))
            {
                if (kind.GetString() != "StandaloneServiceInit" || names.Count != 1) return false;
                var expected = new[] { "Opened", "PreparationStarted", "PinnedSourceAcquired", "ArtifactRestoreStarted", "ArtifactPublishStarted", "Prepared" };
                for (int i = 0; i < history.Length; i++)
                {
                    var entry = history[i];
                    if (!entry.GetProperty("at").TryGetDateTimeOffset(out _) ||
                        !names.Contains(entry.GetProperty("target").GetString() ?? "")) return false;
                    var phase = entry.GetProperty("phase").GetString();
                    if (phase == "InterventionRequired") return i > 0 && i == history.Length - 1;
                    if (i >= expected.Length || phase != expected[i]) return false;
                }
                return history.Length > 0;
            }
            StandaloneAttemptRecovery.RequirePreProvisioning(history, names);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        { return false; }
    }
}
