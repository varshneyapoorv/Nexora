using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Consumers;
using Nexora.Chat.Api.Controllers;
using Nexora.Chat.Api.Realtime;
using Nexora.Chat.Api.Services;
using Nexora.Chat.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var isTesting = builder.Environment.IsEnvironment("Testing");

if (!isTesting)
    builder.AddNpgsqlDbContext<ChatDbContext>("chat-db");

// Shared JWT validation via Identity's JWKS (SECURITY.md A6).
builder.AddNexoraJwtAuthentication();
builder.Services.AddAuthorization();

// SignalR + Redis backplane (plan §9b — required once >1 instance; harmless at 1).
var signalr = builder.Services.AddSignalR();
if (!isTesting)
    signalr.AddStackExchangeRedis(builder.Configuration.GetConnectionString("redis") ?? "");

// Chat services
builder.Services.AddSingleton<ConnectionTracker>();
builder.Services.AddSingleton<SendRateLimiter>(); // M4 — enforced in MessageService (covers hub + REST)
builder.Services.AddScoped<ChatAuthorizer>();
builder.Services.AddScoped<ConversationService>();
builder.Services.AddScoped<MessageService>();

// Read-model reconciler (M10/M2): diffs the projection vs Learning's snapshot.
var internalToken = builder.Configuration["InternalAuth:Token"];
builder.Services.AddHttpClient<LearningEnrollmentClient>(c =>
{
    c.BaseAddress = new Uri("http://learning");
    if (!string.IsNullOrEmpty(internalToken))
        c.DefaultRequestHeaders.Add(InternalApiTokenExtensions.HeaderName, internalToken);
});
if (!isTesting)
    builder.Services.AddHostedService<EnrollmentReconciler>();

if (!isTesting)
{
    builder.Services.AddMassTransit(x =>
    {
        x.AddConsumer<EnrollmentCreatedConsumer>();
        x.AddConsumer<UnenrolledChatConsumer>();
        x.AddEntityFrameworkOutbox<ChatDbContext>(o => { o.UsePostgres(); o.UseBusOutbox(); });
        x.AddConfigureEndpointsCallback((context, _, cfg) => cfg.UseEntityFrameworkOutbox<ChatDbContext>(context));
        x.UsingRabbitMq((context, cfg) =>
        {
            cfg.Host(builder.Configuration.GetConnectionString("rabbitmq"));
            cfg.ConfigureEndpoints(context);
        });
    });
}

builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<SendMessageRequestValidator>();

// The SignalR JS client sends the access token as ?access_token= on the ws handshake.
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
{
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs/chat"))
                ctx.Token = token;
            return Task.CompletedTask;
        },
    };
});

var app = builder.Build();

app.UseNexoraExceptionHandler();
app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat");

app.MapGet("/", () => new { service = "Chat", status = "Milestone 9" });

if (!isTesting)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.MigrateAsync();
}

app.Run();

public partial class Program;
public sealed class ChatApiMarker;
