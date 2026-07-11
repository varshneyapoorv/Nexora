using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Learning.Domain;

namespace Nexora.Learning.Infrastructure;

public class LearningDbContext(DbContextOptions<LearningDbContext> options) : DbContext(options)
{
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<LessonProgress> LessonProgress => Set<LessonProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Enrollment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CourseTitleSnapshot).HasMaxLength(200);
            e.HasIndex(x => x.OrderId).IsUnique();                    // P3 idempotency
            e.HasIndex(x => new { x.UserId, x.CourseId }).IsUnique(); // one enrollment per user+course
        });

        modelBuilder.Entity<LessonProgress>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.LessonId }).IsUnique(); // last-write-wins upsert target
            e.HasIndex(x => new { x.UserId, x.CourseId });            // resume list per course
        });

        // MassTransit inbox/outbox: consumer dedup + EnrollmentCreated published
        // in the same transaction as the enrollment row (§1.6).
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
