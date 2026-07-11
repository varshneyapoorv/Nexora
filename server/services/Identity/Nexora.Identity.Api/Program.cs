using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Nexora.Identity.Api.Auth;
using Nexora.Identity.Api.Contracts;
using Nexora.Identity.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

// ── Database (identity-db — this service's OWN db, invariant #2) ────────────
if (!builder.Environment.IsEnvironment("Testing"))
{
    // Aspire injects the connection string + health checks + telemetry.
    builder.AddNpgsqlDbContext<NexoraIdentityDbContext>("identity-db");
}

// ── ASP.NET Identity core: hashing, lockout, unique email (A1/A2) ──────────
builder.Services
    .AddIdentityCore<AppUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        o.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<NexoraIdentityDbContext>();

// PBKDF2 work factor above default (A2).
builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 210_000);

// ── Token services ──────────────────────────────────────────────────────────
builder.Services.AddSingleton<RsaKeyService>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<RefreshTokenService>();

// ── AuthN/AuthZ — Identity validates its own tokens with its LOCAL key ─────
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<RsaKeyService, IConfiguration>((o, keys, cfg) =>
    {
        o.MapInboundClaims = false; // keep raw claim names (sub, email, role)
        o.TokenValidationParameters = new()
        {
            ValidIssuer = cfg["Jwt:Issuer"] ?? "nexora.identity",
            ValidAudience = cfg["Jwt:Audience"] ?? "nexora.api",
            IssuerSigningKey = keys.SigningKey,
            RoleClaimType = TokenService.RoleClaim,
            NameClaimType = JwtRegisteredClaimNames.Sub,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

// ── Controllers + FluentValidation on every inbound DTO ────────────────────
builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

app.MapDefaultEndpoints();

// /internal/* requires the shared service token (S2 stopgap; per-service identity M10).
app.UseInternalApiToken();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// JWKS — public signing key for gateway/services (A6). Internal-only: the
// gateway routes /api/auth/** here, so /.well-known/* is NOT internet-reachable.
app.MapGet("/.well-known/jwks.json", (RsaKeyService keys) => Results.Json(keys.ExportJwks()));

app.MapGet("/", () => new { service = "Identity", status = "Milestone 2" });

// ── Migrate + seed (skipped under WebApplicationFactory tests) ──────────────
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<NexoraIdentityDbContext>();
    await db.Database.MigrateAsync();
    await IdentitySeeder.SeedAdminAsync(scope.ServiceProvider, app.Configuration, app.Logger);
}

app.Run();

public partial class Program; // exposes entry point to WebApplicationFactory (tests)

// Stable marker type for WebApplicationFactory<T> in tests (avoids the
// ambiguous global `Program` when multiple API assemblies are referenced).
public sealed class IdentityApiMarker;
