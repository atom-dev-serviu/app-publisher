using LanguageExt;
using LanguageExt.Common;
using VSlices.Spaces;
using VSlices.Spaces.Traits;

namespace Templates.Spaces.Definitions;

public sealed record ItemId :
    DiscreteSpace<ItemId>,
    Transformable<ItemId.Input, ItemId>
{
    public readonly record struct Input(Guid Value);

    private ItemId(Guid value) => Value = value;

    public Guid Value { get; }

    public static Fin<ItemId> Transform(Input input) =>
        input.Value == Guid.Empty
            ? Error.New("Item ID cannot be empty.")
            : new ItemId(input.Value);

    public override string ToString() => Value.ToString();
}
