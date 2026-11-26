using Templates.Spaces.Definitions;
using VSlices.Spaces;

namespace Templates.RegressionTests;

public class TemplateItemTests
{
    [Fact]
    public void Valid_name_is_trimmed()
    {
        var result = ItemName.Transform(new("  example  "));
        Assert.Equal("example", result.Match(Succ: x => x.Value, Fail: _ => ""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    public void Empty_name_is_rejected(string input) =>
        Assert.True(ItemName.Transform(new(input)).IsFail);

    [Fact]
    public void Name_longer_than_limit_is_rejected() =>
        Assert.True(ItemName.Transform(new(new string('x', 121))).IsFail);

    [Fact]
    public void Empty_id_is_rejected() =>
        Assert.True(ItemId.Transform(new(Guid.Empty)).IsFail);

    [Fact]
    public void Evolving_item_preserves_source_and_identity()
    {
        var item = ValidItem("before");
        var updated = item.Update(state => state with { Name = ValidName("after") });
        var next = updated.Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());
        Assert.Equal(item.Id.Value, next.Id.Value);
        Assert.Equal("before", item.Name.Value);
        Assert.Equal("after", next.Name.Value);
        Assert.NotSame(item, next);
    }

    [Fact]
    public void Evolve_rejects_a_transition_between_individually_valid_items_with_different_ids()
    {
        var first = ValidItem("first");
        var second = ValidItem("second");

        Assert.True(Item.Evolve(first.CurrentState, second.CurrentState).IsFail);
        Assert.Equal("first", first.Name.Value);
        Assert.Equal("second", second.Name.Value);
    }

    [Fact]
    public void Discrete_spaces_use_semantic_value_equality()
    {
        var backing = Guid.NewGuid();
        var firstId = ItemId.Transform(new(backing)).Match(
            Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var sameId = ItemId.Transform(new(backing)).Match(
            Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var firstName = ValidName("example");
        var sameName = ValidName("  example  ");
        var revisedName = ValidName("revised");

        Assert.Equal(firstId, sameId);
        Assert.True(firstId == sameId);
        Assert.Equal(firstId.GetHashCode(), sameId.GetHashCode());
        Assert.Equal(firstName, sameName);
        Assert.True(firstName == sameName);
        Assert.NotEqual(firstName, revisedName);

        var first = Item.Transform(new(firstId, firstName)).Match(
            Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var equivalent = Item.Transform(new(sameId, sameName)).Match(
            Succ: value => value, Fail: _ => throw new InvalidOperationException());
        var differentState = Item.Transform(new(sameId, revisedName)).Match(
            Succ: value => value, Fail: _ => throw new InvalidOperationException());

        Assert.Equal(first, equivalent);
        Assert.True(first == equivalent);
        Assert.False(first != equivalent);
        Assert.Equal(first.GetHashCode(), equivalent.GetHashCode());
        Assert.NotEqual(first, differentState);
        Assert.True(first != differentState);
    }

    private static Item ValidItem(string name) =>
        Item.Transform(new(ValidId(), ValidName(name))).Match(
            Succ: x => x, Fail: _ => throw new InvalidOperationException());

    private static ItemId ValidId() =>
        ItemId.Transform(new(Guid.NewGuid())).Match(
            Succ: x => x, Fail: _ => throw new InvalidOperationException());

    private static ItemName ValidName(string name) =>
        ItemName.Transform(new(name)).Match(
            Succ: x => x, Fail: _ => throw new InvalidOperationException());
}
