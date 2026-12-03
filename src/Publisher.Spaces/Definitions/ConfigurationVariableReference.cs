using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// The first operational provider is the IIS application-pool environment.
// This is a restricted .NET configuration name, not a shell variable expansion.
public sealed record ConfigurationVariableReference : DiscreteSpace<ConfigurationVariableReference>,
    Transformable<ConfigurationVariableReference.Input, ConfigurationVariableReference>
{
    public readonly record struct Input(string Value);
    private ConfigurationVariableReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<ConfigurationVariableReference> Transform(Input input)
    {
        var name = input.Value;
        if (name is not { Length: > 0 and <= 180 } ||
            !char.IsAsciiLetter(name[0]) ||
            name.Split("__", StringSplitOptions.None).Any(part =>
                part.Length == 0 || !(char.IsAsciiLetter(part[0]) || part.All(char.IsAsciiDigit)) ||
                !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) ||
            name.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("COMPLUS_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("SQLCONNSTR_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("SQLAZURECONNSTR_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("MYSQLCONNSTR_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("CUSTOMCONNSTR_", StringComparison.OrdinalIgnoreCase) ||
            new[] { "PATH", "PORT", "TEMP", "TMP", "SystemRoot", "WINDIR", "USERNAME", "USERPROFILE" }
                .Contains(name, StringComparer.OrdinalIgnoreCase))
            return Error.New("Unsupported application configuration variable reference.");
        return new ConfigurationVariableReference(name);
    }
}
