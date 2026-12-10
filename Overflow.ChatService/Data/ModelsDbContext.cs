using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Data;

/// <summary>Context for the database shared by staging and production. Migrations must be additive only.</summary>
public class ModelsDbContext(DbContextOptions<ModelsDbContext> options) : DbContext(options)
{
    public DbSet<CatalogModel> Catalog => Set<CatalogModel>();
    public DbSet<ModelPull> Pulls => Set<ModelPull>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CatalogModel>(e =>
        {
            e.ToTable("chat_models");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasMaxLength(100);
            e.Property(m => m.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(m => m.Provider).HasMaxLength(32).IsRequired();
            e.Property(m => m.Visibility).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.UpdatedBy).HasMaxLength(100);
            e.Property(m => m.Revision).IsConcurrencyToken();
            // Exactly one default model: at most one row may have IsDefault = true.
            e.HasIndex(m => m.IsDefault).IsUnique().HasFilter("\"IsDefault\" = true");
        });

        modelBuilder.Entity<ModelPull>(e =>
        {
            e.ToTable("model_pulls");
            e.HasKey(p => p.Name);
            e.Property(p => p.Name).HasMaxLength(100);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(p => p.Error).HasMaxLength(500);
            // Two environments starting the same pull concurrently: the second update fails instead of running a duplicate pull.
            e.Property(p => p.UpdatedAt).IsConcurrencyToken();
        });
    }
}
