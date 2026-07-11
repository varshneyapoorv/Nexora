using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Nexora.Tests.Catalog;

/// <summary>
/// Test auth scheme: reads identity from request headers so tests exercise the
/// REAL authorization pipeline (policies, roles, the CourseOwner handler) without
/// minting RS256 tokens. No header ⇒ anonymous (so public endpoints + 401 work).
///   X-Test-Sub / X-Test-Role / X-Test-Name / X-Test-EducatorStatus
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Scheme = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var sub = Request.Headers["X-Test-Sub"].ToString();
        if (string.IsNullOrEmpty(sub))
            return Task.FromResult(AuthenticateResult.NoResult()); // anonymous

        var claims = new List<Claim>
        {
            new("sub", sub),
            new("name", Request.Headers["X-Test-Name"].ToString() is { Length: > 0 } n ? n : "Test User"),
        };
        var role = Request.Headers["X-Test-Role"].ToString();
        if (!string.IsNullOrEmpty(role)) claims.Add(new Claim("role", role));
        var status = Request.Headers["X-Test-EducatorStatus"].ToString();
        if (!string.IsNullOrEmpty(status)) claims.Add(new Claim("educator_status", status));

        var identity = new ClaimsIdentity(claims, Scheme, nameType: "sub", roleType: "role");
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
