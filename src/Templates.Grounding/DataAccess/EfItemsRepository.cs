using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Templates.Spaces.Definitions;
using VSlices.Work.Algebra;
using VSlices.Work;

namespace Templates.Grounding.DataAccess;

public sealed class EfItemsRepository(IDbContextFactory<ItemsDbContext> contexts) : PointReader<Item, ItemId>, PointWriter<Item>, PointRemover<Item, ItemId>
{
    public OptionT<IO, Item> ReadOrDefault(ItemId id) =>
        OptionT.lift<IO, Item>(IO.lift(() =>
        {
            using var db = contexts.CreateDbContext();
            var row = db.Items.AsNoTracking().SingleOrDefault(x => x.Id == id.Value);
            return row is null
                ? Option<Item>.None
                : LanguageExt.Prelude.Some(ToDomain(row));
        }));

    public IO<Unit> Write(Item item) => IO.lift(() =>
    {
        using var db = contexts.CreateDbContext();
        var row = db.Items.SingleOrDefault(x => x.Id == item.Id.Value);
        if (row is null)
            db.Items.Add(ToRow(item));
        else
            row.Name = item.Name.Value;
        db.SaveChanges();
        return LanguageExt.Prelude.unit;
    });

    public IO<Unit> Remove(ItemId id) => Delete(id);

    public IO<Item> Create(Item item) => IO.lift(() =>
    {
        using var db = contexts.CreateDbContext();
        db.Items.Add(ToRow(item));
        db.SaveChanges();
        return item;
    });

    public IO<Item> Read(ItemId id) => IO.lift(() =>
    {
        using var db = contexts.CreateDbContext();
        var row = db.Items.AsNoTracking().SingleOrDefault(x => x.Id == id.Value)
            ?? throw new KeyNotFoundException("Item does not exist.");
        return ToDomain(row);
    });

    public IO<Item> Update(Item item) => IO.lift(() =>
    {
        using var db = contexts.CreateDbContext();
        var row = db.Items.SingleOrDefault(x => x.Id == item.Id.Value)
            ?? throw new KeyNotFoundException("Item does not exist.");
        row.Name = item.Name.Value;
        db.SaveChanges();
        return item;
    });

    public IO<Unit> Delete(ItemId id) => IO.lift(() =>
    {
        using var db = contexts.CreateDbContext();
        var row = db.Items.SingleOrDefault(x => x.Id == id.Value)
            ?? throw new KeyNotFoundException("Item does not exist.");
        db.Items.Remove(row);
        db.SaveChanges();
        return LanguageExt.Prelude.unit;
    });

    private static ItemRow ToRow(Item item) => new() { Id = item.Id.Value, Name = item.Name.Value };

    private static Item ToDomain(ItemRow row)
    {
        var id = ItemId.Transform(new(row.Id))
            .Match(Succ: x => x, Fail: _ => throw new InvalidOperationException("Invalid stored ID."));
        var name = ItemName.Transform(new(row.Name))
            .Match(Succ: x => x, Fail: _ => throw new InvalidOperationException("Invalid stored name."));
        return Item.Transform(new(id, name))
            .Match(Succ: x => x, Fail: _ => throw new InvalidOperationException("Invalid stored item."));
    }
}
