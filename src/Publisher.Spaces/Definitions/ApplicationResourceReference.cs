using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// AppHost owns the resource identity. This is the supported naming convention
// of the static discovery contract, not a new identity issued by Publisher.
public sealed record ApplicationResourceReference : DiscreteSpace<ApplicationResourceReference>,
    Transformable<ApplicationResourceReference.Input, ApplicationResourceReference>
{
    public readonly record struct Input(string Value);
    private ApplicationResourceReference(string value) => Value = value;
    public string Value { get; }

    public static Fin<ApplicationResourceReference> Transform(Input input) =>
        input.Value is { Length: > 0 and <= 100 } name &&
        char.IsAsciiLetterLower(name[0]) &&
        name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')
            ? new ApplicationResourceReference(name)
            : Error.New("Unsupported AppHost resource name; use a lowercase ASCII resource name.");
}
