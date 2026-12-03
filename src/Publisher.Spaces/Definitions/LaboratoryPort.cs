using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A local HTTP laboratory port. This is not a claim of availability.
public sealed record LaboratoryPort : DiscreteSpace<LaboratoryPort>, Transformable<LaboratoryPort.Input, LaboratoryPort>
{
    public readonly record struct Input(int Value);
    private LaboratoryPort(int value) => Value = value;
    public int Value { get; }
    public static Fin<LaboratoryPort> Transform(Input input) =>
        input.Value is >= 1024 and <= 65535
            ? new LaboratoryPort(input.Value)
            : Error.New("Laboratory HTTP port must be between 1024 and 65535.");
}
