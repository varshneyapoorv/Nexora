using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Payments.Domain;

namespace Nexora.Payments.Infrastructure;

public class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Split> Splits => Set<Split>();
    public DbSet<LedgerEntry> Ledger => Set<LedgerEntry>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CourseTitle).HasMaxLength(200);
            e.Property(x => x.RazorpayOrderId).HasMaxLength(100);
            e.Property(x => x.RazorpayPaymentId).HasMaxLength(100);
            e.Property(x => x.CommissionPct).HasPrecision(5, 4);
            // /verify looks the order up by the Razorpay id — and idempotent
            // replays depend on exactly one order per Razorpay order.
            e.HasIndex(x => x.RazorpayOrderId).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CourseId });
            // DB-enforced "one VERIFIED order per user+course": the two-tabs race
            // where both orders pass the read-then-act guard loses here instead of
            // double-paying the educator (external review, 2026-07-04). Works on
            // Postgres and Sqlite (both support partial indexes; Verified == 1).
            e.HasIndex(x => new { x.UserId, x.CourseId })
                .HasDatabaseName("IX_Orders_UserId_CourseId_Verified")
                .IsUnique()
                .HasFilter("\"Status\" = 1");
            e.HasOne(x => x.Split).WithOne().HasForeignKey<Split>(x => x.OrderId);
        });

        modelBuilder.Entity<Split>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.RouteTransferId).HasMaxLength(100);
            e.Property(x => x.FailureReason).HasMaxLength(500);
            e.HasIndex(x => x.OrderId).IsUnique();       // one split per order (P3/P6)
            e.HasIndex(x => x.TransferStatus);           // Admin dashboard: Pending/Failed
        });

        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EducatorId);
            e.HasIndex(x => new { x.OrderId, x.Type }).IsUnique(); // one Credit + one Debit max per order
        });

        modelBuilder.Entity<WebhookEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.EventId).HasMaxLength(100);
            e.Property(x => x.EventType).HasMaxLength(100);
            e.HasIndex(x => x.EventId).IsUnique();       // P4 — duplicate delivery dedup
        });

        // MassTransit transactional outbox (hardened §1.4): the event row commits
        // in the SAME transaction as the state change; a relay publishes after commit.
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
