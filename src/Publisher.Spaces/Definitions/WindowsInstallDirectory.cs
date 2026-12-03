using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A canonical local Windows directory observation. Equality preserves the
// observed string; safety comparisons deliberately use case-insensitive paths.
public sealed record WindowsInstallDirectory : DiscreteSpace<WindowsInstallDirectory>, Transformable<WindowsInstallDirectory.Input, WindowsInstallDirectory>
{
    public readonly record struct Input(string Value);
    private WindowsInstallDirectory(string value) => Value = value;
    public string Value { get; }

    public static Fin<WindowsInstallDirectory> Transform(Input input)
    {
        var value = input.Value?.Replace('/', '\\').TrimEnd('\\');
        if (value is null || value.Length < 4 || !char.IsAsciiLetter(value[0]) || value[1] != ':' || value[2] != '\\' ||
            value[3..].Split('\\').Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." ||
                p.EndsWith('.') || p.EndsWith(' ') || p.Any(c => char.IsControl(c) || c is ':' or '*' or '?' or '"' or '<' or '>' or '|' or '%')))
            return Error.New("Expected a non-root, canonical local Windows installation directory.");
        return new WindowsInstallDirectory(value);
    }

    public bool ContainsOrEquals(string other)
    {
        var value = other.Replace('/', '\\').TrimEnd('\\');
        return Value.Equals(value, StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(Value + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
