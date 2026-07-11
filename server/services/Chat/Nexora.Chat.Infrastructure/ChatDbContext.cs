using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Domain;

namespace Nexora.Chat.Infrastructure;

public class ChatDbContext(DbContextOptions<ChatDbContext> options) : DbContext(options)
{
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ConnectionRequest> ConnectionRequests => Set<ConnectionRequest>();
    public DbSet<UserRelationship> Relationships => Set<UserRelationship>();
    public DbSet<EnrollmentProjection> EnrollmentProjections => Set<EnrollmentProjection>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Conversation>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasMany(x => x.Participants).WithOne().HasForeignKey(p => p.ConversationId);
            e.Property(x => x.PairKey).HasMaxLength(80);
            e.HasIndex(x => new { x.Type, x.PairKey }).IsUnique(); // one thread per pair+type (review #17)
        });
        b.Entity<Participant>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ConversationId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UserId); // "my conversations"
        });
        b.Entity<Message>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Body).HasMaxLength(4000);
            e.HasIndex(x => new { x.ConversationId, x.SentAt }); // thread history, ordered
        });
        b.Entity<ConnectionRequest>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.FromUserId, x.ToUserId }).IsUnique(); // one live request per direction
            e.HasIndex(x => x.ToUserId); // incoming queue
        });
        b.Entity<UserRelationship>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.OtherUserId }).IsUnique();
        });
        b.Entity<EnrollmentProjection>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.CourseId }).IsUnique(); // upsert target
            e.HasIndex(x => new { x.UserId, x.EducatorId });          // S↔E send-time lookup
            e.HasIndex(x => x.CourseId);                              // S↔S shared-course lookup
        });
        b.Entity<UserSettings>(e => e.HasKey(x => x.UserId));

        // MassTransit inbox/outbox: consume EnrollmentCreated/Unenrolled, publish
        // MessageReceived (offline notify) — all transactional with the state change.
        b.AddInboxStateEntity();
        b.AddOutboxMessageEntity();
        b.AddOutboxStateEntity();

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            foreach (var p in b.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                p.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
    }
}
