using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Nexora.Payments.Api.Auth;

/// <summary>Claims helpers — the ONLY place user identity is read from (the
/// signed JWT), never from a request body (Z1). Same pattern as Catalog.</summary>
public static class CallerContext
{
    /// <summary>Caller's user id, or Guid.Empty when the token has no usable sub —
    /// callers MUST treat Guid.Empty as unauthenticated, never as an id.</summary>
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
