using LanguageExt;
using LanguageExt.Common;
using VSlices.Spaces;
using VSlices.Spaces.Traits;

namespace Templates.Spaces.Definitions;

public sealed record ItemName :
    DiscreteSpace<ItemName>,
    Transformable<ItemName.Input, ItemName>
{
    public readonly record struct Input(string Value);

    private ItemName(string value) => Value = value;

    public string Value { get; }

    public static Fin<ItemName> Transform(Input input) =>
        string.IsNullOrWhiteSpace(input.Value)
            ? Error.New("Item name is required.")
            : input.Value.Trim().Length > 120
                ? Error.New("Item name exceeds 120 characters.")
                : new ItemName(input.Value.Trim());

    public override string ToString() => Value;
}
