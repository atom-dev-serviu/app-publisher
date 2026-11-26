using Microsoft.EntityFrameworkCore;

namespace Templates.Grounding.DataAccess;

/// <summary>Example SQL Server persistence owned by this service.</summary>
public sealed class ItemsDbContext(DbContextOptions<ItemsDbContext> options) : DbContext(options)
{
    public DbSet<ItemRow> Items => Set<ItemRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("Templates");
        modelBuilder.Entity<ItemRow>(entity =>
        {
            entity.ToTable("Items");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(120);
        });
    }
}

public sealed class ItemRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
