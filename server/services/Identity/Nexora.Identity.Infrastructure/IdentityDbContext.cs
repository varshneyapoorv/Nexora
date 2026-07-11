using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Domain;

namespace Nexora.Identity.Infrastructure;

/// <summary>identity-db — this service's OWN database (CLAUDE.md invariant #2).
/// IdentityUserContext (not IdentityDbContext base) → user tables only, no role tables.</summary>
public class NexoraIdentityDbContext(DbContextOptions<NexoraIdentityDbContext> options)
    : IdentityUserContext<AppUser, Guid>(options)
{
    public DbSet<EducatorProfile> EducatorProfiles => Set<EducatorProfile>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(u =>
        {
            u.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
            u.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        });

        builder.Entity<EducatorProfile>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.Property(x => x.ApprovalStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Bio).HasMaxLength(2000);
            e.Property(x => x.RouteLinkedAccountId).HasMaxLength(100);
            e.HasOne<AppUser>().WithOne().HasForeignKey<EducatorProfile>(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(r =>
        {
            r.HasIndex(x => x.TokenHash).IsUnique();
            r.HasIndex(x => x.FamilyId);
            r.HasIndex(x => x.UserId);
            r.Property(x => x.TokenHash).HasMaxLength(88).IsRequired();
            r.Property(x => x.ReplacedByTokenHash).HasMaxLength(88);
            r.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
