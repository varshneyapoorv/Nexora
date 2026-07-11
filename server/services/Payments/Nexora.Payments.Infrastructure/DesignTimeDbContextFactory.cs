using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Payments.Infrastructure;

/// <summary>For `dotnet ef` only — never used at runtime (Aspire injects the real connection).</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql("Host=localhost;Database=payments-db;Username=postgres;Password=design-time-only")
            .Options;
        return new PaymentsDbContext(options);
    }
}
