using System.Text.RegularExpressions;

namespace Publisher.Grounding;

// Subprocess output is untrusted: it can contain access tokens, full paths,
// configuration values or secrets emitted by build targets. Retain only a small,
// allowlisted vocabulary of compiler/tool codes and a frontend failure signal.
public sealed record PreparationCommandDiagnostic(
    string Phase, string Participant, string Project, int? ExitCode,
    long DurationMilliseconds, string Failure, string[] Codes);

internal sealed class SafeBuildOutputCodes
{
    private static readonly Regex CodePattern = new(
        @"\b(?:NU[0-9]{4}|CS[0-9]{4}|MSB[0-9]{4}|TS[0-9]{4}|NETSDK[0-9]{4})\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex NpmFailure = new(
        @"\bnpm\s+(?:ERR!|error)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private readonly HashSet<string> codes = new(StringComparer.Ordinal);
    private string tail = "";
    public bool HasFrontendFailure { get; private set; }

    public void Observe(ReadOnlySpan<char> chunk)
    {
        var text = tail + chunk.ToString();
        foreach (Match match in CodePattern.Matches(text))
        {
            if (codes.Count == 16) break;
            codes.Add(match.Value.ToUpperInvariant());
        }
        HasFrontendFailure |= NpmFailure.IsMatch(text);
        // Keep only enough context to recognize a diagnostic token split over
        // process-read boundaries. Never retain arbitrary output beyond this.
        tail = text[^Math.Min(text.Length, 32)..];
    }

    public string[] Codes => codes.OrderBy(x => x, StringComparer.Ordinal).ToArray();

    public static async Task<SafeBuildOutputCodes> Drain(StreamReader reader)
    {
        var result = new SafeBuildOutputCodes();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) != 0)
            result.Observe(buffer.AsSpan(0, read));
        return result;
    }

    public static string Failure(string phase, bool timedOut, IEnumerable<string> foundCodes,
        bool frontendFailure)
    {
        if (timedOut) return "ProcessTimeout";
        var codes = foundCodes.ToArray();
        if (codes.Any(x => x.StartsWith("NU", StringComparison.Ordinal))) return "NuGetFailure";
        if (frontendFailure || codes.Any(x => x.StartsWith("TS", StringComparison.Ordinal)))
            return "FrontendFailure";
        if (codes.Any(x => x.StartsWith("CS", StringComparison.Ordinal))) return "CSharpFailure";
        if (codes.Any(x => x.StartsWith("MSB", StringComparison.Ordinal) ||
                           x.StartsWith("NETSDK", StringComparison.Ordinal)))
            return "MSBuildFailure";
        return phase switch
        {
            "restore" => "RestoreFailed",
            "build" => "BuildFailed",
            "publish" => "PublishFailed",
            _ => "ProcessFailed"
        };
    }
}

// Only this public exception's fixed-label fields are suitable for displaying
// to an operator. Its message never reproduces process output.
public sealed class PreparationCommandFailedException(PreparationCommandDiagnostic diagnostic)
    : IOException($"Preparation {diagnostic.Phase} failed for {diagnostic.Participant} ({diagnostic.Failure}, exit {diagnostic.ExitCode?.ToString() ?? "unknown"}; codes: {string.Join(", ", diagnostic.Codes)}).")
{
    public PreparationCommandDiagnostic Diagnostic { get; } = diagnostic;
}
