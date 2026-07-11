using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Nexora.Catalog.Domain;

namespace Nexora.Catalog.Infrastructure;

/// <summary>catalog-db — this service's OWN database (CLAUDE.md invariant #2).</summary>
public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Lesson> Lessons => Set<Lesson>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Course>(c =>
        {
            c.HasIndex(x => x.Slug).IsUnique();
            c.HasIndex(x => x.EducatorId);
            c.HasIndex(x => x.IsPublished);
            c.Property(x => x.Slug).HasMaxLength(160).IsRequired();
            c.Property(x => x.Title).HasMaxLength(200).IsRequired();
            c.Property(x => x.Subtitle).HasMaxLength(300);
            c.Property(x => x.Description).HasMaxLength(8000);
            c.Property(x => x.ThumbnailUrl).HasMaxLength(1000);
            c.Property(x => x.TrailerUrl).HasMaxLength(1000);
            c.Property(x => x.EducatorDisplayName).HasMaxLength(100).IsRequired();
            c.Property(x => x.Currency).HasMaxLength(3);
            c.Property(x => x.Price).HasPrecision(10, 2);
            c.Property(x => x.Level).HasConversion<string>().HasMaxLength(20);

            c.HasMany(x => x.Sections).WithOne().HasForeignKey(s => s.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Section>(s =>
        {
            s.HasIndex(x => x.CourseId);
            s.Property(x => x.Title).HasMaxLength(200).IsRequired();
            s.HasMany(x => x.Lessons).WithOne().HasForeignKey(l => l.SectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Lesson>(l =>
        {
            l.HasIndex(x => x.SectionId);
            l.Property(x => x.Title).HasMaxLength(200).IsRequired();
            l.Property(x => x.YouTubeVideoId).HasMaxLength(20);
        });

        // MassTransit transactional outbox (M6): LessonPublished/LessonRetired commit
        // with the catalog state change; a relay publishes after commit.
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        // Sqlite (test provider only) can't ORDER BY DateTimeOffset — store it as a
        // sortable long there. Postgres keeps native timestamptz (no converter).
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            foreach (var prop in builder.Model.GetEntityTypes()
                         .SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                prop.SetValueConverter(new DateTimeOffsetToBinaryConverter());
    }
}
