using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// External infrastructure resource declared by AppHost, not an application to deploy.
public sealed record ExternalResourceReference : DiscreteSpace<ExternalResourceReference>, Transformable<ExternalResourceReference.Input, ExternalResourceReference>
{
    public readonly record struct Input(string Value);
    private ExternalResourceReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<ExternalResourceReference> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || input.Value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            return Error.New("Invalid external infrastructure resource name.");
        return new ExternalResourceReference(input.Value);
    }
}
