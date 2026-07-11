using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Health checks, OpenTelemetry, service discovery, resilience (Nexora.ServiceDefaults).
builder.AddServiceDefaults();

// Edge JWT validation (SECURITY.md A6) — services re-validate (defense in depth).
// Keys come from Identity's internal JWKS endpoint via service discovery.
builder.AddNexoraJwtAuthentication();

// Edge ENFORCEMENT (A6/Z4): named policies referenced by YARP routes
// ("AuthorizationPolicy" in appsettings). Admin routes are gated here AND
// re-checked in-service. More policies attach as services land (M3+).
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("authenticated", p => p.RequireAuthenticatedUser())
    .AddPolicy("admin", p => p.RequireRole("Admin"));

// Per-IP rate limit for the auth cluster (A1). The gateway sees the REAL client
// IP (services only see the gateway), so brute-force limiting lives here.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth-per-ip", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // The payment webhook is anonymous by design (auth = HMAC); this bounds how
    // much signature computation an unauthenticated caller can force (S5).
    o.AddPolicy("webhook-per-ip", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // The SignalR hub handshake is anonymous at the edge (auth = ?access_token,
    // enforced in-service). This per-IP cap bounds negotiate/connect spam (review #19).
    o.AddPolicy("hub-per-ip", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

// YARP reverse proxy — the ONLY public entry point (CLAUDE.md invariant #1).
// Gateway is minimal-API hosting by decision (api-design-rules.md): it is pure
// middleware; routes live in appsettings.json and resolve via service discovery.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.UseNexoraExceptionHandler(); // outermost: consistent problem-details, no leak

// Security headers on EVERY response from the public edge (SECURITY.md A3/S5).
// The gateway proxies only JSON APIs + the SignalR hub, so a very strict CSP is
// safe here; the SPA host (Cloudflare Pages) sets its own document CSP (see DEPLOY.md).
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    // HSTS only bites over HTTPS (deploy); harmless locally on http.
    h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    await next();
});

app.MapDefaultEndpoints();

// Belt-and-braces: /internal/* must NEVER leave the mesh. No YARP route matches
// it today, but this guard survives a future route-config mistake (S2).
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/internal"))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => new { service = "Nexora Gateway", status = "up" });

app.MapReverseProxy();

app.Run();
