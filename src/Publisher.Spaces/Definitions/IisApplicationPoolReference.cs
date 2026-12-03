using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record IisApplicationPoolReference : DiscreteSpace<IisApplicationPoolReference>, Transformable<IisApplicationPoolReference.Input, IisApplicationPoolReference>
{
    public readonly record struct Input(string Value);
    private IisApplicationPoolReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<IisApplicationPoolReference> Transform(Input input) =>
        string.IsNullOrWhiteSpace(input.Value) || input.Value.Any(char.IsControl)
            ? Error.New("Invalid IIS application pool reference.")
            : new IisApplicationPoolReference(input.Value);
}
