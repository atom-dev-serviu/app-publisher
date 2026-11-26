using LanguageExt;
using Templates.Grounding;
using Templates.Spaces.Definitions;

namespace Templates.RegressionTests;

/// <summary>Cheap contract regressions deliberately independent of SQL Server and HTTP.</summary>
public sealed class ItemsInMemoryContractTests
{
    private static T Value<T>(Fin<T> result) => result.Match(
        Succ: value => value, Fail: error => throw new InvalidOperationException(error.ToString()));

    [Fact]
    public async Task Concurrent_creates_of_the_same_identity_have_exactly_one_winner()
    {
        var store = new InMemoryItemsRepository();
        var id = Value(ItemId.Transform(new(Guid.NewGuid())));
        var name = Value(ItemName.Transform(new("original")));
        var item = Value(Item.Transform(new(id, name)));

        var attempts = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() =>
        {
            try { store.Create(item).Run(); return true; }
            catch (InvalidOperationException) { return false; }
        })));

        Assert.Single(attempts, accepted => accepted);
        Assert.Equal(23, attempts.Count(accepted => !accepted));
        Assert.Equal(item, store.Read(id).Run());
    }

    [Fact]
    public void Missing_update_and_delete_must_fail_without_creating_an_item()
    {
        var store = new InMemoryItemsRepository();
        var id = Value(ItemId.Transform(new(Guid.NewGuid())));
        var name = Value(ItemName.Transform(new("new")));
        var item = Value(Item.Transform(new(id, name)));

        Assert.Throws<KeyNotFoundException>(() => store.Update(item).Run());
        Assert.Throws<KeyNotFoundException>(() => store.Delete(id).Run());
        Assert.Throws<KeyNotFoundException>(() => store.Read(id).Run());

        Assert.Equal(item, store.Create(item).Run());
    }

    [Fact]
    public void State_evolution_and_repository_update_must_not_mutate_the_old_snapshot()
    {
        var store = new InMemoryItemsRepository();
        var id = Value(ItemId.Transform(new(Guid.NewGuid())));
        var original = Value(Item.Transform(new(id, Value(ItemName.Transform(new("before"))))));
        store.Create(original).Run();

        var updated = Value(Item.Evolve(original.CurrentState,
            original.CurrentState with { Name = Value(ItemName.Transform(new("after"))) }));
        Assert.Equal(updated, store.Update(updated).Run());

        Assert.Equal("before", original.Name.Value);
        Assert.Equal("after", store.Read(id).Run().Name.Value);
        Assert.NotSame(original, store.Read(id).Run());
    }
}
