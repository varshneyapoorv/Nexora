using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Media.Api.Clients;
using Nexora.Media.Api.Consumers;
using Nexora.Media.Api.Controllers;
using Nexora.Media.Api.Storage;
using Nexora.Media.Api.Streaming;
using Nexora.Media.Api.Validation;
using Nexora.Media.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

// Database (media-db — this service's OWN db, invariant #2).
if (!isTesting)
    builder.AddNpgsqlDbContext<MediaDbContext>("media-db");

// Shared JWT validation via Identity's JWKS (SECURITY.md A6, defense in depth).
builder.AddNexoraJwtAuthentication();

// Object storage: MinIO in dev, R2 at deploy — same S3 code (see m6.md).
builder.Services.AddOptions<StorageOptions>().BindConfiguration(StorageOptions.SectionName);
if (!isTesting)
    builder.Services.AddSingleton<IObjectStorage, S3ObjectStorage>();

// Quarantine validation (ffprobe — fails closed if unavailable; m6.md PENDING).
builder.Services.AddSingleton<IMediaValidator, FfprobeMediaValidator>();

// Stream authz chain: projection + fallback + enrollment cache + signed cookies.
builder.Services.AddSingleton<StreamCookieService>();
builder.Services.AddSingleton<EnrollmentGrantCache>();
builder.Services.AddScoped<StreamAuthzService>();

// Internal reads (X-Internal-Token — S2 stopgap until M10 per-service identity).
var internalToken = builder.Configuration["InternalAuth:Token"];
builder.Services.AddHttpClient<LearningClient>(c =>
{
    c.BaseAddress = new Uri("http://learning");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});
builder.Services.AddHttpClient<CatalogStreamClient>(c =>
{
    c.BaseAddress = new Uri("http://catalog");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});

// MassTransit: projection + revocation + transcode consumers; VideoUploaded out
// via the EF outbox. Tests wire their own harness.
if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddConsumer<LessonPublishedConsumer>();
        x.AddConsumer<LessonRetiredConsumer>();
        x.AddConsumer<UnenrolledStreamConsumer>();
        x.AddConsumer<VideoReadyConsumer>();
        x.AddConsumer<VideoTranscodeFailedConsumer>();

        x.AddEntityFrameworkOutbox<MediaDbContext>(o =>
        {
            o.UsePostgres();
            o.UseBusOutbox();
        });

        x.AddConfigureEndpointsCallback((context, _, cfg) =>
            cfg.UseEntityFrameworkOutbox<MediaDbContext>(context));

        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            cfg.ConfigureEndpoints(context);
        });
    });
}

builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<CreateUploadRequestValidator>();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

app.MapDefaultEndpoints();

// /internal/* requires the shared service token (S2 stopgap; per-service identity M10).
app.UseInternalApiToken();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/", () => new { service = "Media", status = "Milestone 6" });

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
    await db.Database.MigrateAsync();

    // Dev convenience: MinIO starts empty — create the two buckets.
    await scope.ServiceProvider.GetRequiredService<IObjectStorage>()
        .EnsureBucketsAsync(CancellationToken.None);
}

app.Run();

public partial class Program; // for WebApplicationFactory (tests)

// Stable marker type for WebApplicationFactory<T> in tests.
public sealed class MediaApiMarker;
