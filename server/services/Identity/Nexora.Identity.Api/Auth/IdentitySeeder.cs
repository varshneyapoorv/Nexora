using Microsoft.AspNetCore.Identity;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Auth;

/// <summary>Seeds the single Admin account from config (Admin:Email / Admin:Password
/// via user-secrets — SECURITY.md S3: never committed). Admin can never be created
/// through the public register endpoint (Z1).</summary>
public static class IdentitySeeder
{
    public static async Task SeedAdminAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var email = config["Admin:Email"];
        var password = config["Admin:Password"];

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Admin seed skipped — set it via: dotnet user-secrets set Admin:Email <email> " +
                "&& dotnet user-secrets set Admin:Password <password> (project Nexora.Identity.Api)");
            return;
        }

        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        if (await userManager.FindByEmailAsync(email) is not null)
            return; // already seeded

        var admin = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = config["Admin:DisplayName"] ?? "Platform Admin",
            Role = UserRole.Admin,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var result = await userManager.CreateAsync(admin, password);
        if (result.Succeeded)
            logger.LogInformation("Admin account seeded: {Email}", email);
        else
            logger.LogError("Admin seed FAILED: {Errors}",
                string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
