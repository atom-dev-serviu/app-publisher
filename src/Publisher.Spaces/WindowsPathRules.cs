namespace Publisher.Spaces;

// Windows aliases, device names and ambiguous components cannot be used for
// physical destinations or copied artifact paths.
internal static class WindowsPathRules
{
    public static bool IsSafeSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment is "." or ".." ||
            segment.EndsWith('.') || segment.EndsWith(' ') ||
            segment.Any(c => char.IsControl(c) || c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '~' or '%'))
            return false;
        var name = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return name is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
                (name[3] is >= '0' and <= '9' or '¹' or '²' or '³'));
    }
}
