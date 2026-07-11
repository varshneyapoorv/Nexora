using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Learning.Infrastructure;

/// <summary>For `dotnet ef` only — never used at runtime (Aspire injects the real connection).</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LearningDbContext>
{
    public LearningDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LearningDbContext>()
            .UseNpgsql("Host=localhost;Database=learning-db;Username=postgres;Password=design-time-only")
            .Options;
        return new LearningDbContext(options);
    }
}
