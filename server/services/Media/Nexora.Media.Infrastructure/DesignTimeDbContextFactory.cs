using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Media.Infrastructure;

/// <summary>For `dotnet ef` only — never used at runtime (Aspire injects the real connection).</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MediaDbContext>
{
    public MediaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql("Host=localhost;Database=media-db;Username=postgres;Password=design-time-only")
            .Options;
        return new MediaDbContext(options);
    }
}
