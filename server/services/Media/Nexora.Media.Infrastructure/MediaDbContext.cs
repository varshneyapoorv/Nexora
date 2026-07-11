using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Media.Domain;

namespace Nexora.Media.Infrastructure;

public class MediaDbContext(DbContextOptions<MediaDbContext> options) : DbContext(options)
{
    public DbSet<VideoAsset> Assets => Set<VideoAsset>();
    public DbSet<LessonStreamProjection> LessonProjections => Set<LessonStreamProjection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VideoAsset>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.OriginalFileName).HasMaxLength(300);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.QuarantineKey).HasMaxLength(500);
            e.Property(x => x.HlsPlaylistKey).HasMaxLength(500);
            e.Property(x => x.Qualities).HasMaxLength(100);
            e.Property(x => x.RejectReason).HasMaxLength(500);
            e.HasIndex(x => x.EducatorId);
        });

        modelBuilder.Entity<LessonStreamProjection>(e =>
        {
            e.HasKey(x => x.LessonId); // one row per lesson; upsert on LessonPublished
            e.Property(x => x.YouTubeVideoId).HasMaxLength(20);
            e.HasIndex(x => x.CourseId);
        });

        // MassTransit inbox/outbox: VideoUploaded commits with the asset state;
        // consumers (LessonPublished/Retired, Unenrolled, VideoReady) dedup via inbox.
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        // Sqlite (test provider only) can't ORDER BY DateTimeOffset — store it as a
        // sortable long there. Postgres keeps native timestamptz (no converter).
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            foreach (var prop in modelBuilder.Model.GetEntityTypes()
                         .SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                prop.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
    }
}
