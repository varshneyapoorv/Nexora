using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Interim service-to-service auth for /internal/* endpoints (SECURITY.md S2).
/// A shared token (AppHost-generated per run, env `InternalAuth__Token`) must be
/// presented in X-Internal-Token. This is deliberately NOT the invariant-#6 end
/// state — full per-service identity (mTLS / signed service JWT) lands at M10 —
/// but it closes the "flat internal network" hole: an SSRF or compromised
/// neighbour can no longer read payout accounts or course ownership unauthenticated.
/// Fails CLOSED: no configured token ⇒ every /internal request is 401.
/// </summary>
public static class InternalApiTokenExtensions
{
    public const string HeaderName = "X-Internal-Token";

    public static WebApplication UseInternalApiToken(this WebApplication app)
    {
        var configured = app.Configuration["InternalAuth:Token"];
        var configuredBytes = string.IsNullOrEmpty(configured) ? null : Encoding.UTF8.GetBytes(configured);
        if (configuredBytes is null)
            app.Logger.LogWarning("InternalAuth:Token is not configured — ALL /internal/* requests will be rejected (fails closed)");

        app.UseWhen(
            ctx => ctx.Request.Path.StartsWithSegments("/internal"),
            branch => branch.Use(async (ctx, next) =>
            {
                var presented = ctx.Request.Headers[HeaderName].ToString();
                if (configuredBytes is null
                    || presented.Length == 0
                    || !CryptographicOperations.FixedTimeEquals(configuredBytes, Encoding.UTF8.GetBytes(presented)))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
                await next();
            }));

        return app;
    }
}
