using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Nexora.Catalog.Api;
using Nexora.Catalog.Api.Auth;
using Nexora.Catalog.Api.Contracts;
using Nexora.Catalog.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

// Database (catalog-db — this service's OWN db, invariant #2).
if (!isTesting)
    builder.AddNpgsqlDbContext<CatalogDbContext>("catalog-db");

// MassTransit + outbox (M6): LessonPublished/LessonRetired feed Media's
// stream-authz projection. Tests wire their own harness.
if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddEntityFrameworkOutbox<CatalogDbContext>(o =>
        {
            o.UsePostgres();
            o.UseBusOutbox();
        });

        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            cfg.ConfigureEndpoints(context);
        });
    });
}

// Shared JWT validation via Identity's JWKS (SECURITY.md A6, defense in depth).
builder.AddNexoraJwtAuthentication();

// Resource-based ownership authorization (Z2).
builder.Services.AddSingleton<IAuthorizationHandler, CourseOwnerHandler>();

// Media internal read — verifies asset ownership at lesson attach (Z2).
// X-Internal-Token attached (S2 stopgap until M10 per-service identity).
var internalToken = builder.Configuration["InternalAuth:Token"];
builder.Services.AddHttpClient<Nexora.Catalog.Api.Clients.MediaClient>(c =>
{
    c.BaseAddress = new Uri("http://media");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});

builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<CreateCourseRequestValidator>();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

app.MapDefaultEndpoints();

// /internal/* requires the shared service token (S2 stopgap; per-service identity M10).
app.UseInternalApiToken();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/", () => new { service = "Catalog", status = "Milestone 3" });

// Migrate + seed (skipped under WebApplicationFactory tests).
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
    await db.Database.MigrateAsync();
    await CatalogSeeder.SeedAsync(db, app.Logger);
}

app.Run();

public partial class Program; // for WebApplicationFactory (tests)

// Stable marker type for WebApplicationFactory<T> in tests.
public sealed class CatalogApiMarker;
