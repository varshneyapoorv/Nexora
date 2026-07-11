using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Payments.Api.Clients;
using Nexora.Payments.Api.Contracts;
using Nexora.Payments.Api.Razorpay;
using Nexora.Payments.Api.Services;
using Nexora.Payments.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

// Database (payments-db — this service's OWN db, invariant #2).
if (!isTesting)
    builder.AddNpgsqlDbContext<PaymentsDbContext>("payments-db");

// Shared JWT validation via Identity's JWKS (SECURITY.md A6, defense in depth).
builder.AddNexoraJwtAuthentication();

// Razorpay: options from user-secrets/env ("Razorpay" section) — never committed.
builder.Services.AddOptions<RazorpayOptions>()
    .BindConfiguration(RazorpayOptions.SectionName)
    .Validate(o => o.CommissionPct is >= 0m and <= 1m, "Razorpay:CommissionPct must be within 0..1");
builder.Services.AddHttpClient<IRazorpayGateway, RazorpayHttpGateway>(c =>
    c.BaseAddress = new Uri("https://api.razorpay.com/v1/"));

// Internal service reads via Aspire service discovery (invariant #2: API, never tables).
// The shared internal token authenticates us to /internal/* (S2 stopgap until M10).
var internalToken = builder.Configuration["InternalAuth:Token"];
builder.Services.AddHttpClient<CatalogClient>(c =>
{
    c.BaseAddress = new Uri("http://catalog");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});
builder.Services.AddHttpClient<IdentityClient>(c =>
{
    c.BaseAddress = new Uri("http://identity");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});

builder.Services.AddScoped<TransferService>();
if (!isTesting)
    builder.Services.AddHostedService<TransferRetryService>();

// MassTransit + transactional outbox (§1.4). Under Testing the harness provides
// the bus + in-memory transport; only the RabbitMQ/outbox wiring below is skipped.
if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddEntityFrameworkOutbox<PaymentsDbContext>(o =>
        {
            o.UsePostgres();
            o.UseBusOutbox(); // publishes commit WITH SaveChanges, relay delivers after
        });

        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            cfg.ConfigureEndpoints(context);
        });
    });
}

builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<CreateCheckoutRequestValidator>();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapGet("/", () => new { service = "Payments", status = "Milestone 5" });

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();

public partial class Program; // for WebApplicationFactory (tests)

// Stable marker type for WebApplicationFactory<T> in tests.
public sealed class PaymentsApiMarker;
