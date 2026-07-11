using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Identity.Infrastructure;

/// <summary>For `dotnet ef` design-time only — never used at runtime
/// (runtime connection string is injected by Aspire).</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<NexoraIdentityDbContext>
{
    public NexoraIdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NexoraIdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=identity-db;Username=postgres;Password=design-time-only")
            .Options;
        return new NexoraIdentityDbContext(options);
    }
}
