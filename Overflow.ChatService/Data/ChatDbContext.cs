using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Data;

public class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    // "simple" keeps search language-agnostic (users write in English and Ukrainian).
    public const string SearchConfig = "simple";

    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Message> Messages => Set<Message>();

    // NpgsqlTsVector implements IEnumerable<Lexeme>, so EF flags the (correct) scalar tsvector mapping as an
    // "accidental scalar collection" (EF 10636) on every startup. Npgsql offers no PrimitiveCollection mapping for
    // tsvector, so the warning is a false positive for these two generated columns.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ConfigureWarnings(w => w.Ignore(CoreEventId.AccidentalScalarCollection));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Topic>(e =>
        {
            e.Property(t => t.UserId).HasMaxLength(64).IsRequired();
            e.Property(t => t.Title).HasMaxLength(Topic.MaxTitleLength).IsRequired();
            e.Property(t => t.DefaultModelId).HasMaxLength(100).IsRequired();
            e.Property(t => t.TitleSource).HasConversion<string>().HasMaxLength(16);

            e.HasIndex(t => new { t.UserId, t.IsPinned, t.PinnedAt, t.UpdatedAt })
                .IsDescending(false, true, true, true);

            e.HasGeneratedTsVectorColumn(t => t.SearchVector, SearchConfig, t => new { t.Title })
                .HasIndex(t => t.SearchVector)
                .HasMethod("GIN");

            e.HasMany(t => t.Messages)
                .WithOne()
                .HasForeignKey(m => m.TopicId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.Property(m => m.Role).HasConversion<string>().HasMaxLength(16);
            e.Property(m => m.Status).HasConversion<string>().HasMaxLength(16);
            // Optimistic concurrency: competing rating updates fail instead of publishing a stale Previous.
            e.Property(m => m.Rating).HasConversion<string>().HasMaxLength(8).IsConcurrencyToken();
            e.Property(m => m.ModelId).HasMaxLength(100);

            e.ComplexCollection(m => m.Sources, s => s.ToJson());

            e.HasIndex(m => new { m.TopicId, m.CreatedAt });

            e.HasGeneratedTsVectorColumn(m => m.SearchVector, SearchConfig, m => new { m.Content })
                .HasIndex(m => m.SearchVector)
                .HasMethod("GIN");
        });
    }
}
