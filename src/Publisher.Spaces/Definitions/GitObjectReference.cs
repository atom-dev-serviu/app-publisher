using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record GitObjectReference : DiscreteSpace<GitObjectReference>, Transformable<GitObjectReference.Input, GitObjectReference>
{
    public readonly record struct Input(string Value);
    private GitObjectReference(string value) => Value = value;
    public string Value { get; }

    public static Fin<GitObjectReference> Transform(Input input) =>
        input.Value is { Length: 40 or 64 } value && value.All(char.IsAsciiHexDigit) && value.Any(c => c != '0')
            ? new GitObjectReference(value.ToLowerInvariant())
            : Error.New("Invalid Git object reference.");
}
