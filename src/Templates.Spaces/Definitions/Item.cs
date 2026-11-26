using LanguageExt;
using LanguageExt.Common;
using System.Runtime.CompilerServices;
using VSlices.Spaces;
using VSlices.Spaces.Traits;

namespace Templates.Spaces.Definitions;

/// <summary>A semantic point with an immutable, explicitly evolvable state.</summary>
public sealed record Item :
    DiscreteSpace<Item>,
    Transformable<Item.Input, Item>,
    Evolvable<Item, Item.State>
{
    public readonly record struct Input(ItemId Id, ItemName Name);

    public sealed record State
    {
        private State(ItemId id, ItemName name)
        {
            Id = id;
            Name = name;
        }

        // Immutable identity: the record 'with' expression cannot replace the ID.
        public ItemId Id { get; }
        public ItemName Name { get; init; }
    }

    private Item(State state) => CurrentState = state;

    public State CurrentState { get; }
    public ItemId Id => CurrentState.Id;
    public ItemName Name => CurrentState.Name;

    // State cannot be constructed by consumers of Item.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern State NewState(ItemId id, ItemName name);

    public static Fin<Item> Transform(Input input) =>
        new Item(NewState(input.Id, input.Name));

    public static Fin<Item> Evolve(State old, State @new) =>
        old.Id.Value != @new.Id.Value
            ? Error.New("Item identity cannot change during evolution.")
            : new Item(@new);
}
