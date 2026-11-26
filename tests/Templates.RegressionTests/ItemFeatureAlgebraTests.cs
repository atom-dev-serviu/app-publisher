using Templates.Grounding;
using LanguageExt;
using Templates.Spaces.Definitions;
using Templates.Work.Items;
using Templates.Work.Items.Features;

namespace Templates.RegressionTests;

public sealed class ItemFeatureAlgebraTests
{
    private static T RequireSuccess<T>(Fin<T> result) =>
        result.Match(
            Succ: value => value,
            Fail: error => throw new InvalidOperationException(error.ToString()));

    [Fact]
    public void Each_feature_receives_only_its_declared_algebra_view()
    {
        var repo = new InMemoryItemsRepository();
        var runtime = new ItemAlgebra(repo, repo, repo);

        Assert.IsAssignableFrom<CreateItem.Algebra>(runtime);
        Assert.IsAssignableFrom<ReadItem.Algebra>(runtime);
        Assert.IsAssignableFrom<UpdateItem.Algebra>(runtime);
        Assert.IsAssignableFrom<DeleteItem.Algebra>(runtime);

        Assert.False(typeof(VSlices.Work.Algebra.HasPointWriter<Item>)
            .IsAssignableFrom(typeof(ReadItem.Algebra)));
        Assert.False(typeof(VSlices.Work.Algebra.HasPointReader<Item, ItemId>)
            .IsAssignableFrom(typeof(DeleteItem.Algebra)));
    }

    [Fact]
    public void Features_execute_through_composed_point_algebra()
    {
        var repository = new InMemoryItemsRepository();
        var algebra = new ItemAlgebra(repository, repository, repository);
        var id = ItemId.Transform(new(Guid.NewGuid()))
            .Match(Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var originalName = ItemName.Transform(new("original"))
            .Match(Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var updatedName = ItemName.Transform(new("updated"))
            .Match(Succ: value => value, Fail: _ => throw new InvalidOperationException());

        var created = RequireSuccess(CreateItem.Get(new(id, originalName)).Run(algebra));
        Assert.Equal("original", created.Item.Name.Value);

        var duplicate = CreateItem.Get(new(id, originalName)).Run(algebra);
        Assert.True(duplicate.Match(Succ: _ => false, Fail: _ => true));

        var read = RequireSuccess(ReadItem.Get(new(id)).Run(algebra));
        Assert.Equal("original", read.Item.Name.Value);

        var updated = RequireSuccess(UpdateItem.Get(new(id, updatedName)).Run(algebra));
        Assert.Equal("updated", updated.Item.Name.Value);
        Assert.Equal("original", created.Item.Name.Value);

        var deleted = RequireSuccess(DeleteItem.Get(new(id)).Run(algebra));
        Assert.Equal(id.Value, deleted.Id.Value);
        Assert.ThrowsAny<Exception>(() => repository.Read(id).Run());
    }
}
