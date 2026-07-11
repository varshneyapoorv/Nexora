using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Learning.Api.Consumers;
using Nexora.Learning.Api.Controllers;
using Nexora.Learning.Api.Progress;
using Nexora.Learning.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

// Database (learning-db — this service's OWN db, invariant #2).
if (!isTesting)
    builder.AddNpgsqlDbContext<LearningDbContext>("learning-db");

// Shared JWT validation via Identity's JWKS (SECURITY.md A6, defense in depth).
builder.AddNexoraJwtAuthentication();

// Progress buffer (plan §9): Redis in the mesh, in-memory double under tests.
if (!isTesting)
{
    builder.AddRedisClient("redis");
    builder.Services.AddSingleton<IProgressBuffer, RedisProgressBuffer>();
    builder.Services.AddHostedService<ProgressFlushService>();
}
else
{
    builder.Services.AddSingleton<IProgressBuffer, InMemoryProgressBuffer>();
}

// MassTransit: consumes PaymentVerified/Unenrolled; inbox dedup + outbox
// EnrollmentCreated in the same transaction (§1.6). Tests wire their own harness.
if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddConsumer<PaymentVerifiedConsumer>();
        x.AddConsumer<UnenrolledConsumer>();

        x.AddEntityFrameworkOutbox<LearningDbContext>(o =>
        {
            o.UsePostgres();
            o.UseBusOutbox();
        });

        x.AddConfigureEndpointsCallback((context, _, cfg) =>
            cfg.UseEntityFrameworkOutbox<LearningDbContext>(context));

        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            cfg.ConfigureEndpoints(context);
        });
    });
}

builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<SaveProgressRequestValidator>();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

app.MapDefaultEndpoints();

// /internal/* requires the shared service token (S2 stopgap; per-service identity M10).
app.UseInternalApiToken();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/", () => new { service = "Learning", status = "Milestone 5" });

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();

public partial class Program; // for WebApplicationFactory (tests)

// Stable marker type for WebApplicationFactory<T> in tests.
public sealed class LearningApiMarker;
