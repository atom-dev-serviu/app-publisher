using System.Collections.Concurrent;
using LanguageExt;
using Templates.Spaces.Definitions;
using VSlices.Work.Algebra;
using VSlices.Work;

namespace Templates.Grounding;

/// <summary>Nonpersistent process-local demonstration adapter.</summary>
public sealed class InMemoryItemsRepository : PointReader<Item, ItemId>, PointWriter<Item>, PointRemover<Item, ItemId>
{
    private readonly ConcurrentDictionary<Guid, Item> _items = new();

    public OptionT<IO, Item> ReadOrDefault(ItemId id) =>
        OptionT.lift<IO, Item>(IO.lift(() =>
            _items.TryGetValue(id.Value, out var value)
                ? LanguageExt.Prelude.Some(value)
                : Option<Item>.None));

    public IO<Unit> Write(Item item) =>
        IO.lift(() =>
        {
            _items[item.Id.Value] = item;
            return LanguageExt.Prelude.unit;
        });

    public IO<Unit> Remove(ItemId id) => Delete(id);

    public IO<Item> Create(Item item) =>
        IO.lift(() => _items.TryAdd(item.Id.Value, item)
            ? item
            : throw new InvalidOperationException("Item already exists."));

    public IO<Item> Read(ItemId id) =>
        IO.lift(() => _items.TryGetValue(id.Value, out var item)
            ? item
            : throw new KeyNotFoundException("Item does not exist."));

    public IO<Item> Update(Item item) =>
        IO.lift(() =>
        {
            while (true)
            {
                if (!_items.TryGetValue(item.Id.Value, out var previous))
                    throw new KeyNotFoundException("Item does not exist.");
                if (_items.TryUpdate(item.Id.Value, item, previous))
                    return item;
            }
        });

    public IO<Unit> Delete(ItemId id) =>
        IO.lift(() => _items.TryRemove(id.Value, out _)
            ? LanguageExt.Prelude.unit
            : throw new KeyNotFoundException("Item does not exist."));
}
