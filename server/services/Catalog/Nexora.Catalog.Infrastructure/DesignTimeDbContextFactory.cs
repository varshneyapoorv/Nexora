using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Catalog.Infrastructure;

/// <summary>For `dotnet ef` design-time only — never used at runtime.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql("Host=localhost;Database=catalog-db;Username=postgres;Password=design-time-only")
            .Options;
        return new CatalogDbContext(options);
    }
}
