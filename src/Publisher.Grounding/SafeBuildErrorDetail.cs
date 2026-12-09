using System.Text.RegularExpressions;

namespace Publisher.Grounding;

public sealed record SafeBuildErrorDetail(string Code, string? File, int? Line, int? Column, string Description);

// Bounded, allowlisted projections only: never save arbitrary tool text.
// Source locations must resolve inside the owned source checkout.
internal sealed class SafeBuildErrorCollector(string? root)
{
    private readonly List<SafeBuildErrorDetail> details = new();
    private readonly System.Text.StringBuilder line = new();
    private bool overflow;
    private static readonly Regex Pattern = new(
        @"^(?:(?<file>[^()\r\n]{1,1024})\((?<line>[0-9]{1,8})(?:,(?<column>[0-9]{1,8}))?\)\s*:\s*)?(?:[^:\r\n]{1,100}:\s*)?error\s+(?<code>CS[0-9]{4}|NU[0-9]{4}|MSB[0-9]{4}|TS[0-9]{4}|NETSDK[0-9]{4})\s*:\s*(?<message>.*)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    private static readonly Regex MissingMember = new(
        @"^'(?<type>[A-Za-z_][A-Za-z0-9_.]{0,79})' does not contain a definition for '(?<member>[A-Za-z_][A-Za-z0-9_]{0,79})'",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public void Observe(ReadOnlySpan<char> chunk)
    {
        foreach (var c in chunk)
        {
            if (c == '\n') { CompleteLine(); continue; }
            if (overflow) continue;
            if (line.Length >= 8192) { overflow = true; line.Clear(); continue; }
            line.Append(c);
        }
    }

    public void CompleteLine()
    {
        if (!overflow && line.Length > 0 && details.Count < 16)
        {
            try
            {
                var match = Pattern.Match(line.ToString().Trim());
                if (match.Success)
                {
                    var code = match.Groups["code"].Value.ToUpperInvariant();
                    var file = RelativeFile(match.Groups["file"].Value);
                    int? row = file is not null && int.TryParse(match.Groups["line"].Value, out var r) && r > 0 ? r : null;
                    int? col = row is not null && int.TryParse(match.Groups["column"].Value, out var c) && c > 0 ? c : null;
                    var detail = new SafeBuildErrorDetail(code, file, row, col,
                        Describe(code, match.Groups["message"].Value, file, row));
                    if (!details.Contains(detail)) details.Add(detail);
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        line.Clear();
        overflow = false;
    }

    public SafeBuildErrorDetail[] Details => details.ToArray();

    private string? RelativeFile(string raw)
    {
        if (root is null || raw.Length == 0 || raw.Any(char.IsControl)) return null;
        try
        {
            var full = Path.GetFullPath(raw.Trim(), root);
            var relative = Path.GetRelativePath(root, full);
            if (Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relative.Length > 512 || !relative.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '\\' or '.' or '_' or '-' or ' ') ||
                Sensitive(relative) || !File.Exists(full)) return null;
            // Do not follow a link from untrusted build output when reading a source line.
            var current = root;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return null;
            }
            return relative.Replace('\\', '/');
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        { return null; }
    }

    private string Describe(string code, string message, string? file, int? row)
    {
        if (code == "CS1061")
        {
            // Reconstruct a known compiler message, not its arbitrary suffix.
            // The member must also be present in the reported source line.
            var match = MissingMember.Match(message);
            if (match.Success && file is not null && row is > 0 and <= 100000 &&
                !Sensitive(match.Groups["type"].Value) && !Sensitive(match.Groups["member"].Value))
            {
                var member = match.Groups["member"].Value;
                try
                {
                    var full = Path.Combine(root!, file);
                    if (new FileInfo(full).Length <= 1_048_576 &&
                        File.ReadLines(full).Skip(row.Value - 1).FirstOrDefault() is { } source &&
                        Regex.IsMatch(source, @"\b" + Regex.Escape(member) + @"\b", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                        return $"'{match.Groups["type"].Value}' does not contain a definition for '{member}'.";
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or RegexMatchTimeoutException) { }
            }
            return "The referenced type has no matching member or accessible extension method.";
        }
        return code switch
        {
            "CS0246" => "A type or namespace could not be found.",
            "CS0103" => "A name is not defined in the current context.",
            "CS1002" => "A semicolon is expected.",
            "NU1301" => "NuGet could not load a package source service index.",
            "NU1101" => "NuGet could not find a required package.",
            "NU1102" => "NuGet could not find a required package version.",
            "NU1605" => "NuGet detected a package downgrade.",
            "MSB3073" => "An external command invoked by MSBuild failed.",
            "NETSDK1045" => "The installed SDK does not support the requested target framework.",
            "TS2304" => "TypeScript could not find a name.",
            _ => "Tool reported an error; free-form output withheld."
        };
    }

    private static bool Sensitive(string value) =>
        new[] { "github_pat_", "ghp_", "gho_", "ghu_", "ghs_", "ghr_", "password", "secret=", "token=" }
            .Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
