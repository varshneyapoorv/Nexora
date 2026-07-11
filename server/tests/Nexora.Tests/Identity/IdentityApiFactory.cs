using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Tests.Identity;

/// <summary>Identity service through the real pipeline (WebApplicationFactory),
/// with Sqlite in-memory instead of Aspire-injected Postgres.</summary>
public class IdentityApiFactory : WebApplicationFactory<IdentityApiMarker>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing"); // skips AddNpgsqlDbContext + migrate/seed

        builder.ConfigureServices(services =>
        {
            _connection.Open();
            services.AddDbContext<NexoraIdentityDbContext>(o => o.UseSqlite(_connection));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<NexoraIdentityDbContext>()
                .Database.EnsureCreated();
        });
    }

    /// <summary>Seed an Admin directly (the public API can never create one — Z1).</summary>
    public async Task<(string Email, string Password)> SeedAdminAsync()
    {
        const string email = "admin@nexora.test";
        const string password = "Admin-Passw0rd!";
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await userManager.FindByEmailAsync(email) is null)
        {
            await userManager.CreateAsync(new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                DisplayName = "Test Admin",
                Role = UserRole.Admin,
                CreatedAt = DateTimeOffset.UtcNow,
            }, password);
        }
        return (email, password);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}
