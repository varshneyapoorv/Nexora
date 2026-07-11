using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nexora.Chat.Infrastructure;

/// <summary>For `dotnet ef` only — never used at runtime (Aspire injects the real connection).</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ChatDbContext>
{
    public ChatDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql("Host=localhost;Database=chat-db;Username=postgres;Password=design-time-only")
            .Options;
        return new ChatDbContext(options);
    }
}
