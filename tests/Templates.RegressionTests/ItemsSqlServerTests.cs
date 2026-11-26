using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Testcontainers.MsSql;
using Templates.Grounding.DataAccess;
using Templates.Spaces.Definitions;
using VSlices.Spaces;

namespace Templates.RegressionTests;

public class ItemsSqlServerTests
{
    [Fact]
    [Trait("Category", "SqlServer")]
    public async Task Sql_repository_persists_crud_across_contexts()
    {
        await using var container = new MsSqlBuilder().Build();
        await container.StartAsync(TestContext.Current.CancellationToken);

        var options = new DbContextOptionsBuilder<ItemsDbContext>()
            .UseSqlServer(container.GetConnectionString()).Options;
        using (var setup = new ItemsDbContext(options))
            await setup.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        var factory = new PooledDbContextFactory<ItemsDbContext>(options);
        var repo = new EfItemsRepository(factory);
        var id = ItemId.Transform(new(Guid.NewGuid())).Match(
            Succ: x => x, Fail: _ => throw new InvalidOperationException());
        var initial = Item.Transform(new(id, ValidName("first"))).Match(
            Succ: x => x, Fail: _ => throw new InvalidOperationException());
        Assert.Equal("first", repo.Create(initial).Run().Name.Value);
        Assert.Equal("first", repo.Read(id).Run().Name.Value);

        var updated = initial.Update(state => state with { Name = ValidName("second") })
            .Match(Succ: x => x, Fail: _ => throw new InvalidOperationException());
        repo.Update(updated).Run();
        Assert.Equal("second", repo.Read(id).Run().Name.Value);
        repo.Delete(id).Run();
        Assert.ThrowsAny<Exception>(() => repo.Read(id).Run());
    }

    private static ItemName ValidName(string value) =>
        ItemName.Transform(new(value)).Match(
            Succ: name => name, Fail: _ => throw new InvalidOperationException());
}
