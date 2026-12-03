using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Path relative to the Composition root, using canonical Git separators.
public sealed record CompositionProjectReference : DiscreteSpace<CompositionProjectReference>, Transformable<CompositionProjectReference.Input, CompositionProjectReference>
{
    public readonly record struct Input(string Value);
    private CompositionProjectReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<CompositionProjectReference> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || !input.Value.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            input.Value.Any(c => char.IsControl(c) || c is '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|') ||
            input.Value.Split('/').Any(p => p is "" or "." or ".."))
            return Error.New("Expected a confined, relative .csproj reference.");
        return new CompositionProjectReference(input.Value);
    }
}
