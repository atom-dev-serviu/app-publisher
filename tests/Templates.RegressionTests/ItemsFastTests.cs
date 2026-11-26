using Templates.Grounding;
using Templates.Spaces.Definitions;
using VSlices.Spaces;

namespace Templates.RegressionTests;

public class ItemsFastTests
{
    [Fact]
    public void In_memory_repository_creates_reads_updates_and_deletes()
    {
        var repo = new InMemoryItemsRepository();
        var original = ValidItem("initial");
        Assert.Equal("initial", repo.Create(original).Run().Name.Value);
        Assert.Equal("initial", repo.Read(original.Id).Run().Name.Value);

        var revised = original.Update(state => state with { Name = ValidName("changed") })
            .Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());
        Assert.Equal("changed", repo.Update(revised).Run().Name.Value);
        Assert.Equal("changed", repo.Read(original.Id).Run().Name.Value);
        repo.Delete(original.Id).Run();

        Assert.ThrowsAny<Exception>(() => repo.Read(original.Id).Run());
    }

    private static Item ValidItem(string name) =>
        Item.Transform(new(
            ItemId.Transform(new(Guid.NewGuid())).Match(Succ: x => x, Fail: _ => throw new InvalidOperationException()),
            ValidName(name))).Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());

    private static ItemName ValidName(string text) =>
        ItemName.Transform(new(text)).Match(Succ: value => value, Fail: _ => throw new InvalidOperationException());
}
