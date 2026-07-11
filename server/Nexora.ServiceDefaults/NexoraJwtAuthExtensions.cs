using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Shared JWT validation for the gateway and every non-Identity service
/// (SECURITY.md A6 — validate at gateway AND re-validate in-service). Signing keys
/// come from Identity's JWKS endpoint (service discovery), fetched ASYNCHRONOUSLY
/// by a background service and cached. The validation path only reads the cache —
/// never blocks on I/O — which is why key resolution is a pure in-memory lookup.
/// </summary>
public static class NexoraJwtAuthExtensions
{
    public const string RoleClaim = "role";

    public static IHostApplicationBuilder AddNexoraJwtAuthentication(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<JwksCache>();
        builder.Services.AddHostedService<JwksRefreshService>();

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<JwksCache, IConfiguration>((o, jwks, cfg) =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = cfg["Jwt:Issuer"] ?? "nexora.identity",
                    ValidAudience = cfg["Jwt:Audience"] ?? "nexora.api",
                    ValidAlgorithms = ["RS256"], // pin RS256 explicitly (defense-in-depth vs alg confusion)
                    RoleClaimType = RoleClaim,
                    NameClaimType = "sub",
                    ClockSkew = TimeSpan.FromSeconds(30),
                    // Pure in-memory read — the background service keeps this fresh.
                    IssuerSigningKeyResolver = (_, _, _, _) => jwks.Keys,
                };
            });
        builder.Services.AddAuthorization();
        return builder;
    }
}

/// <summary>Thread-safe cache of Identity's current signing keys.</summary>
public sealed class JwksCache
{
    private volatile IReadOnlyCollection<SecurityKey> _keys = [];
    public IReadOnlyCollection<SecurityKey> Keys => _keys;
    public void Set(IReadOnlyCollection<SecurityKey> keys) => _keys = keys;
}

/// <summary>
/// Loads Identity's JWKS on a background task (non-blocking startup, with retry) and
/// refreshes periodically — all async, off the request path. Until the first load
/// completes, validation fails CLOSED (empty key set ⇒ 401), never open.
/// </summary>
public sealed class JwksRefreshService(
    JwksCache cache,
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    ILogger<JwksRefreshService> logger) : IHostedService, IDisposable
{
    private Timer? _timer;
    private readonly CancellationTokenSource _cts = new();
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);

    private string JwksUrl =>
        config["Jwt:JwksUrl"] ?? "http://identity/.well-known/jwks.json"; // service-discovery host

    public Task StartAsync(CancellationToken ct)
    {
        // Non-blocking: load in the background with retry so a slow/absent Identity
        // never delays this service's startup. Periodic refresh keeps keys current.
        _ = Task.Run(() => InitialLoadAsync(_cts.Token), _cts.Token);
        _timer = new Timer(async _ => await TryRefreshAsync(_cts.Token),
            null, RefreshInterval, RefreshInterval);
        return Task.CompletedTask;
    }

    private async Task InitialLoadAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (await TryRefreshAsync(ct)) return;
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<bool> TryRefreshAsync(CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient("nexora-jwks");
            var json = await client.GetStringAsync(JwksUrl, ct);
            var set = new JsonWebKeySet(json);
            if (set.Keys.Count > 0)
            {
                cache.Set([.. set.Keys]);
                logger.LogInformation("JWKS loaded from {Url} ({Count} key(s))", JwksUrl, set.Keys.Count);
                return true;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "JWKS refresh from {Url} failed; keeping cached keys", JwksUrl);
        }
        return false;
    }

    public Task StopAsync(CancellationToken ct)
    {
        _cts.Cancel();
        _timer?.Change(Timeout.Infinite, 0);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _cts.Dispose();
    }
}
